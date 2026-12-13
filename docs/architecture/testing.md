# Testing strategy

Scope: what is tested where, with which tools, how tests get real dependencies, and what CI runs.

## Key decisions
- **Assertions**: MSTest's built-in `Assert` only.
- **Test doubles**: no mocking library. Hand-written fakes where needed, plus Microsoft's `FakeTimeProvider` and `FakeLogger`.
- **Architecture tests**: ArchUnitNET (+ Microsoft's BannedApiAnalyzers for API bans).
- **Infrastructure checks**: PSRule for Azure on the generated Bicep, with the Well-Architected rules, as a blocking CI gate. Re-evaluate it if it ever produces false positives that Aspire configuration can't address.
- **Load testing**: later (Azure Load Testing when added).

## Principles
- **Real dependencies over test doubles for infrastructure.** EF Core's own guidance: test against the production database system rather than the in-memory provider or SQLite. Locally that is the Azure SQL Database container (`mcr.microsoft.com/mssql/azure-sql-db-server`), the closest local match to Azure SQL, and it runs natively on x64 and ARM64. One pin in `Starter.AppHost/Infrastructure/SqlContainerImage.cs` covers the app database, the Service Bus emulator's SQL sidecar and the test AppHost (linked into it as a source file). The image is in public preview and publishes only `latest`, so it is pinned to the multi-architecture index digest; to update, copy the top-level digest from `docker buildx imagetools inspect mcr.microsoft.com/mssql/azure-sql-db-server:latest`. The emulator keeps its own SQL container without a data volume rather than sharing the app's: on a restart it issues an `ALTER DATABASE` against its existing databases that the Azure SQL Database engine rejects (error 5008), so it must start empty each time. The in-memory provider is not used anywhere.
- **No test doubles for our own code paths that matter** (auth, validation, ProblemDetails, outbox): integration tests run the real API pipeline in-process.
- **Doubles only at the edges we don't own**: time and logging, via Microsoft packages.
- **Aspire is the container orchestrator for tests too** (no Testcontainers): focused tests start just the containers they need with `DistributedApplicationTestingBuilder`; system tests start the whole AppHost.
- **Every rule in the architecture docs that can be checked automatically has a test.**

## Test projects

```
tests/
  Starter.Testing/                       # shared helpers (class library, not a test project)
  Starter.TestAppHost/                   # SQL-only AppHost for the integration test fixtures
  Starter.ArchitectureTests/             # structure & conventions (ArchUnitNET) — no Docker
  Starter.BuildingBlocks.Tests/          # unit: building blocks + service defaults — no Docker
  Starter.ContractTests/                 # OpenAPI + integration-event schemas  — no Docker
  Modules/Orders/
    Starter.Orders.Tests/                # unit: domain                         — no Docker
    Starter.Orders.IntegrationTests/     # API in-process + real SQL engine     — Docker
  Starter.SystemTests/                   # whole AppHost via Aspire              — Docker
ps-rule.yaml                             # PSRule for Azure configuration
.ps-rule/                                # analyse.ps1 + justified SuppressionGroups
```
The "add module" template creates the two module test projects alongside the module.

## Layer 1 — Unit tests (`Starter.<Module>.Tests`)
- Aggregates, value objects, domain services, union outcomes. No DbContext, no DI container.
- Bulk of the business-rule tests live here; they run in milliseconds.
```csharp
[TestMethod]
public void Cancel_WhenShipped_ReturnsConflict()
{
    var order = OrderBuilder.Shipped().Build();

    var outcome = order.Cancel("changed my mind", Clock.Now);

    Assert.IsInstanceOfType<ConflictError>(outcome.Value);
}
```

## Layer 2 — Module integration tests (`Starter.<Module>.IntegrationTests`)
**Host**: the real `Starter.Api` in-process via `WebApplicationFactory<Program>` (Microsoft.AspNetCore.Mvc.Testing), environment `Testing`:
- A SQL-only test AppHost starts one SQL container (the Azure SQL Database image) per test assembly via `DistributedApplicationTestingBuilder.CreateAsync<TEntryPoint>()`. The assembly fixture applies module migrations before the tests run and disposes the AppHost at assembly cleanup. If the container or its database doesn't start, the fixture (like the system tests' `AppFixture`) retries once with a fresh AppHost and otherwise fails with a `StartupFailedException` that lists every resource's state and the end of its log (`StartupDiagnostics`), because the test platform hides standard error during assembly setup. Aspire opens a single connection to create the database right after the server reports healthy, and CI saw that start fail intermittently while several SQL containers started at once.
- **Real JWT bearer validation** with a test signing key — tests mint tokens via `Starter.Testing` (`api.CreateUserClient(OrdersPermissions.Write)`, `api.CreateServiceClient(...)`, or `api.CreateClient(TestCaller.User(...) with { UserRoles = [...], Claims = [...] })` for any other caller). Authorization policies run for real; no fake auth handler.
- HybridCache in memory (as everywhere); no Worker, so outbox rows stay in the table where tests can inspect them.
- Feature flags set through test configuration (`feature_management:feature_flags`), so flag-dependent behaviour is tested with the flag on and off.

**Isolation**:
- HTTP-level tests: every test creates its own data (new IDs) and never assumes empty tables → safe to run in parallel, no cleanup.
- Handler/query-level tests (DbContext directly): EF Core's recommended pattern — each test runs inside a transaction that is never committed.

**What these tests cover** (per endpoint, mostly generated from templates in `Starter.Testing`):
- Happy path: status, body, `Location`, `ETag`.
- Each union error case → status + ProblemDetails `code`.
- Validation → 400 with field errors.
- **Authorization matrix** (data-driven from endpoint metadata): no token → 401; token without the permission → 403; the scope name sent as an app role → 403; correct scope (user) and correct app role (service) → success. Where the endpoint requires a user role: scope without the role → 403, role without the scope → 403, scope and role → success. A delegated-only endpoint expects the service caller to be refused (403). An optional `arrangeAuthorizedCaller` hook prepares each caller expected to succeed (extra claims, seeded rows such as a registered user). Route values come from `AuthorizationMatrix.PathFor`, which gives each parameter the first sample value its route constraints accept (a GUID, a number, `true`, a date, a word), so `{id:int}` routes reach authorization instead of answering 404.
- Idempotency: replay returns the same response with `Idempotency-Replayed`; reused key with different body → 422.
- Concurrency: missing `If-Match` → 428; stale ETag → 412.
- Feature-gated endpoints: 404 when the flag is off; an undefined flag evaluates to off.
- Audit: each state-changing endpoint writes exactly the expected audit entry in the same transaction; rolled-back requests write none; classified properties never have values.
- Outbox: expected `OutboxMessages` row (subject, ordering key, `InitiatedBy`, payload) written in the same transaction as the change.
- **Consumers**: integration event handlers invoked through the real dispatcher with a fabricated message (no Service Bus) → state change + inbox row + audit entry with `OnBehalfOfId`; same message twice → handled once.

The module fixture accepts a custom API factory for handwritten doubles. Its consumer registry uses real catalog publications with unrelated subscriptions removed. The authorization matrix accepts per-endpoint route samples. Dev and Prod startup validation covers every composed job and resolves module jobs in scope.

## Layer 3 — System tests (`Starter.SystemTests`)
Whole application via `DistributedApplicationTestingBuilder.CreateAsync<Projects.Starter_AppHost>()` with the Local profile: the Azure SQL Database container, Service Bus emulator, Durable Task Scheduler emulator, API, Worker, migration service.

Few, each a business flow across processes:
- Migrations succeed and the API reports ready.
- Place order → `OrderPlacedV1` relayed → handled by the consumer.
- Same message delivered twice → handled once.
- A dead-lettered message replayed by the `dlq-replay` job → handled once, only by its subscription.
- `RetryLater` → redelivered as scheduled copies → handled once; `RetryLater` every time → dead-lettered as `retries-exhausted`, and a replay starts the schedule again.
- A workflow (Durable Task orchestration) ships the order once, on behalf of the customer.
- The smoke test and each scheduled job exit successfully when their resource is started.

Poison messages and settlement decisions are covered by `SettlementPolicy`'s unit tests and the consumer integration tests. The template's topology has no ordered (session) subscription, so no system test covers one ([Known gaps](../known-gaps.md)).

Waits use Aspire's resource-state notifications and polling with timeouts — never fixed sleeps.

Every declared external HTTP service must have a loopback handler in `AppFixture.ConfigureStubs`. AppHost tests replace provider addresses and disable the development provider-key source before starting processes. SQL and the broker remain real local dependencies.

## Layer 4 — Architecture tests (`Starter.ArchitectureTests`, ArchUnitNET)
This is the one numbered list of architecture rules. The other architecture docs and the tests' failure messages use these numbers.

Structure rules (assembly/type dependencies, read from IL by ArchUnitNET):
1. Nothing references a host. Hosts reference only building blocks, `Starter.Platform`, `Starter.ServiceDefaults` and the module catalog.
2. Modules reference other modules' `.Contracts` only.
3. `.Contracts` reference only the BCL + `Starter.SharedKernel`.
4. Building blocks and `Starter.Platform` never reference modules.
5. `Domain` namespaces don't use EF Core, ASP.NET Core or Azure SDK types.
6. Module implementation types are `internal` except the module entry point.
7. `Starter.Api` doesn't reference the Service Bus SDK.

Endpoint rules (enumerate the API's `EndpointDataSource` from a test host, no database needed — plain MSTest):
8. Every endpoint except health declares a permission.
9. Every create-style `POST` requires an idempotency key.
10. Every non-GET endpoint with a route parameter named `id` (any case) or ending in `Id` requires `If-Match`.
11. Every endpoint belongs to a versioned group.
12. Every module exposes an audit read endpoint protected by an audit permission and a user role.
12a. Every user role an endpoint requires is declared in its module's `UserRoles`, is named `<Module>.<Name>`, and differs from every scope and `.All` app role.

Messaging rules:
13. Module messaging declarations compose successfully. Every concrete `IIntegrationEventHandler<T>` is declared on a subscription in its module. The subscription filter is derived from those declarations.
14. Every integration event type name ends in a version suffix (`V1`, `V2`, …) and lives in a `.Contracts` project.

Configuration, flags, audit, telemetry, registration:
15. Every `*Options` class has a validator registered with `ValidateOnStart`.
16. Every feature-flag constant has `[FeatureFlag(Owner, RemoveBy)]`, and **the build fails once a `RemoveBy` date has passed**.
17. Every aggregate root implements `IAuditable` or is marked `[NotAudited]` with justification.
18. Custom meters/activity sources are named `Starter.*`; metric tags come from an allow-list per meter.
19. Every module project is referenced by the module catalog and listed once in `ModuleCatalog.All`, and no host references a module directly (fails with the missing line).
20. Only hosts reference `Starter.Platform`, `Starter.ServiceDefaults` and the module catalog; modules use `Starter.Modularity`.
21. Every entity configuration in a module is applied by its module's DbContext.
22. Settings: a key is a host setting or a shared setting, never both; shared-settings overlays are named after an app environment; `Runtime:` keys appear only in `appsettings.Development.json` and `appsettings.Testing.json`; runtime options are registered with `AddRuntimeOptions` and read only through `IRuntimeOptions<T>`.
23. Every declared external service has a valid HTTPS origin in the AppHost's `appsettings.json` and valid job references.

The same project also runs the health-endpoint, authorization-policy, authentication-hook and route-sample checks, and the Dev and Prod startup tests (layer 6).

Two layout rules are reviewed rather than tested: each module's DbContext uses its own schema with no cross-schema foreign keys or queries, and building blocks hold no business concepts.

API bans enforced at compile time with **Microsoft.CodeAnalysis.BannedApiAnalyzers**: `DateTime.Now/UtcNow` (use `TimeProvider`), `Task.Result`/`.Wait()`, EF `UseInMemoryDatabase`, and `IsDevelopment()`/`IsProduction()`/`IsEnvironment()` outside Hosts. Logging analyzers CA1848/CA2254 as errors.

## Layer 5 — Contract tests (`Starter.ContractTests`)
- **OpenAPI drift**: the build-time `openapi/v1.json` must match the committed file.
- **Integration-event schemas**: for every `.Contracts` event type, generate a JSON Schema with `System.Text.Json`'s `JsonSchemaExporter` and compare with the committed `contracts/<subject>.schema.json`.
  - Any difference fails until the snapshot is updated in the PR (visible in review).
  - A compatibility checker fails outright on breaking changes to an existing version: removed properties, changed types, newly required properties. Breaking changes must go into a new `V2` type.
  - Schemas come from each module's source-generated JSON metadata, so they describe what goes on the wire.
  - CI compares with the base branch's snapshots (`CONTRACTS_BASELINE`), so an updated snapshot can't hide a breaking change.

## Layer 6 — Startup & database tests
- Each host (API, Worker, MigrationService) starts with `appsettings.Dev.json` + the Dev shared settings and with `appsettings.Prod.json` + the Prod shared settings (from the AppHost's `appsettings.json`), plus fake wiring values → invalid per-environment settings fail options validation in CI, not during a deploy.
- Database permission tests: app identities can't update/delete audit rows; the retention job deletes only expired rows; the erase job only pseudonymises actor columns.

## Layer 7 — Infrastructure checks (PSRule for Azure)
- CI runs `aspire publish --environment dev` and `--environment prod` to an artifacts folder, then `.ps-rule/analyse.ps1` with the `PSRule` and `PSRule.Rules.Azure` modules ([ADR 0023](../adr/0023-check-infrastructure-with-psrule.md)). The script compiles `main.bicep` and each compute module it doesn't reference to ARM JSON, generates placeholder values for parameters without defaults, and expands them in a resource group named `psrule-<env>`. The `microsoft/ps-rule` action's `.bicepparam` expansion lost most of `main.bicep`'s resources.
- Gap filled ([ADR 0023](../adr/0023-check-infrastructure-with-psrule.md)): Aspire emits NSG rules as child `securityRules` resources, while PSRule's NSG rules read only the inline `properties.securityRules`. The script copies the child rules across before analysis.
- **Baseline**: `Azure.Default` (Well-Architected-aligned, all pillars); `Azure.Pillar.Security` is a stricter option later.
- **Blocking**: any failed rule fails the PR, for both dev and prod output.
- **Suppressions** are `SuppressionGroup`s in `.ps-rule/`, each with its justification as the synopsis and scoped to the environments it applies to through the `psrule-<env>` resource group in each resource ID (`ps-rule.yaml` can only suppress by target name, and Aspire's names carry a hash). Expected examples: dev Service Bus and dev App Configuration public network access (documented dev/prod differences), dev zone redundancy off, dev SQL serverless. Adding a suppression is a reviewed change like any other.
- Results uploaded as SARIF to GitHub code scanning (needs a public repository or GitHub Code Security; the upload doesn't fail the job, the PSRule steps are the gate).
- The Entra templates' Microsoft Graph resources drop out of expansion without errors ([ADR 0023](../adr/0023-check-infrastructure-with-psrule.md)), so they need no exclusion.
- PSRule was kept after review ([ADR 0023](../adr/0023-check-infrastructure-with-psrule.md)): every finding was fixed in the AppHost or is a documented, justified exception.

## Layer 8 — Deployed checks
- **After each deploy and every 5 minutes**: the in-environment smoke-test job (health + 401-without-token).
- **Later**: Azure Load Testing against dev.

## Tooling
- **MSTest 4 on Microsoft.Testing.Platform**, via the `MSTest.Sdk` project SDK; `dotnet test` runs in Microsoft.Testing.Platform mode (configured in `global.json`).
- MSTest built-in `Assert` / `CollectionAssert` / `StringAssert` only.
- Code coverage: `Microsoft.Testing.Extensions.CodeCoverage`, Cobertura reports summarised by ReportGenerator in each CI job's summary. Reported, not gated.
- `Microsoft.Extensions.TimeProvider.Testing` (`FakeTimeProvider`), `Microsoft.Extensions.Diagnostics.Testing` (`FakeLogger`); hand-written fakes for anything else, kept in `Starter.Testing` or the module's test project.
- Test data builders per module (`OrderBuilder`).
- Parallelism: class-level in integration tests (`MSTestParallelizeScope`); system tests serial (`[assembly: DoNotParallelize]`); unit, architecture and contract tests use MSTest's default (no parallelization within an assembly). `dotnet test` still runs test assemblies in parallel.
- Naming: `Method_Scenario_Expected`.

## CI (`ci.yml`, pull requests and pushes to `main`)
```
build ─┬─ fast:        unit + architecture + contract + startup tests, build scripts   (no Docker)
       ├─ integration: module integration + database tests                            (Docker)
       ├─ system:      system tests                                                   (Docker)
       └─ infra:       aspire publish dev + prod → PSRule for Azure (SARIF)
```
All four jobs must pass to merge. Jobs run in parallel after the build.

- **CodeQL** (`--ci github` only): a `codeql.yml` workflow analyses C# (`github/codeql-action`, default query suite) on pull requests, on pushes to `main` and weekly. Results go to code scanning next to PSRule's SARIF. Code scanning alerts are reviewed in the PR; the workflow isn't one of the four merge-blocking jobs until the team has seen how noisy it is.


## Related decisions

- [ADR 0009: Test real composition and contracts](../adr/0009-test-real-composition-and-contracts.md)
- [ADR 0016: Test messaging against the Service Bus emulator](../adr/0016-test-messaging-against-the-service-bus-emulator.md)
- [ADR 0017: Share one SQL container per test assembly from a test AppHost](../adr/0017-share-one-sql-container-per-test-assembly.md)
- [ADR 0023: Check infrastructure with PSRule over the published ARM](../adr/0023-check-infrastructure-with-psrule.md)
