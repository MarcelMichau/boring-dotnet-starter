# Test projects

Find the project and dependencies for unit, module integration and system tests. See [testing strategy](../concepts/testing.md) for the full set of layers.

## Test projects

```text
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

    var outcome = order.Cancel("changed my mind", _clock.GetUtcNow());

    Assert.IsInstanceOfType<ConflictError>(outcome.Value);
}
```

## Layer 2 — Module integration tests (`Starter.<Module>.IntegrationTests`)

**Host**: the real `Starter.Api` in-process via `WebApplicationFactory<Program>` (Microsoft.AspNetCore.Mvc.Testing), environment `Testing`:

- A SQL-only test AppHost starts one SQL container (the Azure SQL Database image) per test assembly via `DistributedApplicationTestingBuilder.CreateAsync<TEntryPoint>()`. The assembly fixture applies module migrations before the tests run and disposes the AppHost at assembly cleanup. The SQL and system test fixtures share [startup and failure handling](#fixture-startup).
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
- **Authorization matrix** checks denied and authorized callers against endpoint metadata. Module tests call `AuthorizationMatrix.RunAsync` with a route prefix. The test fails if no endpoint with a declared permission matches.
  - A request without a token must return 401. An unrelated scope or a scope sent as an app role must return 403. If a user role is required, the scope alone and the role with an unrelated scope must each return 403. A delegated-only endpoint must also return 403 for the matching app role.
  - A user with the required scope and any required role, or a service with the matching app role on an endpoint that accepts services, must get a response other than 401 or 403. The happy-path test checks the actual success status. The optional `arrangeAuthorizedCaller` hook can add claims or seed data for these callers.
  - The architecture test sets a permissive default policy and calls `AuthorizationMatrix.RunDenialsAsync` for every endpoint with a declared permission. It runs the same denial cases, skips authorized callers and accepts an empty catalog.
  - Both checks use `AuthorizationMatrix.PathFor` to pick route values that satisfy constraints, so a route such as `{id:int}` reaches authorization. Module tests can override shared samples with `routeValues`.
- Idempotency: replay returns the same response with `Idempotency-Replayed`; reused key with different body → 422.
- Concurrency: missing `If-Match` → 428; stale ETag → 412.
- Feature-gated endpoints: 404 when the flag is off; an undefined flag evaluates to off.
- Audit: each state-changing endpoint writes exactly the expected audit entry in the same transaction; rolled-back requests write none; classified properties never have values.
- Outbox: expected `OutboxMessages` row (subject, ordering key, `InitiatedBy`, payload) written in the same transaction as the change.
- **Consumers**: integration event handlers invoked through the real dispatcher with a fabricated message (no Service Bus) → state change + inbox row + audit entry with `OnBehalfOfId`; same message twice → handled once.

The module fixture accepts a custom API factory for handwritten doubles. Its consumer registry uses real catalog publications with unrelated subscriptions removed. The authorization matrix accepts per-endpoint route samples. Dev and Prod startup validation covers every composed job and resolves module jobs in scope.

## Layer 3 — System tests (`Starter.SystemTests`)

Whole application via `DistributedApplicationTestingBuilder.CreateAsync<ApplicationHost>()` with the Local profile: the Azure SQL Database container, Service Bus emulator, Durable Task Scheduler emulator, API, Worker, migration service.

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

## Fixture startup

`StartupDiagnostics.StartAsync` gives each attempt six minutes for `SqlServerFixture` or ten minutes for `AppFixture`. The timeout covers building the AppHost, starting it and waiting for readiness. SQL must be healthy and supply a connection string. System tests wait for a healthy API and a running Worker.

A fixture that creates other disposables in `build`, as `AppFixture` does with its loopback stubs, adds them to `attemptResources`, a mutable collection it passes in. A failed attempt disposes them; after a successful start, the fixture owns them.

If the build fails, the fixture disposes `attemptResources` and stops there. After a successful build, a startup or readiness failure, including an attempt timeout, allows one retry with a fresh AppHost. For example, SQL can report healthy just before the database connection is ready. The fixture collects diagnostics while the app is still running, then disposes the app and `attemptResources`. Caller cancellation or a disposal failure prevents a retry.

If startup ultimately fails, read the `StartupFailedException` summary first. It lists the attempts and any diagnostic or cleanup failures before the resource states and the last 40 log lines per resource. The inner exception identifies the final startup error. If log collection fails, cleanup still runs.
