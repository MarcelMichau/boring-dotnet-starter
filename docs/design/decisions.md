# Boring .NET Starter — Decisions (updated 2026-12-11)

> 2026-12-11 (approved after the FSG refresh, issue #9): **delegated-only endpoints**. `RequirePermission(permission, userRole?, delegatedOnly: true)` leaves the `.All` app role out of the endpoint's policy, so services get an authorization 403; the flag on `RequiredPermissionMetadata` tells the authorization matrix and the API docs. Entra keeps registering every permission's app role, with no rule about unused ones.

> 2026-12-11 (approved after the phase 7f CI flakes): the SQL and AppHost test fixtures retry a failed start once and otherwise fail with every resource's state and log tail (`StartupDiagnostics` in `Starter.Testing`), so CI shows why a test container didn't start.

> 2026-12-11 (phase 7f, approved after the questions on issue #9's phase 1 item 4; small defaults and hooks from the Fake Survey Generator port):
> 1. **Authentication hook**: `AddApiPlatform(configureAuthentication)` takes an optional `Action<AuthenticationBuilder>` that runs after the Entra (or local JwtBearer) scheme is registered, so a project can add a second issuer and a policy scheme without editing `Starter.Platform`. Built-in multi-issuer support waits for the identity-model switch.
> 2. **Docs sign-in authority**: `Api:Docs:OAuth:Authority` overrides the authority Scalar signs in against (default `AzureAd:Instance` plus `AzureAd:TenantId`), for a docs client in another tenant such as External ID.
> 3. **Strict JSON numbers**: the API sets `JsonNumberHandling.Strict`, so numbers aren't read from strings and OpenAPI types them as `integer`/`number`, not `integer | string`.
> 4. **Public idempotency lease**: `IdempotencyEndpoints.Lease` (60 s), so a handler can keep its own deadline inside it.
> 5. **Pre-authorized clients with their own scopes**: AppHost configuration `Entra:Environments:<Dev|Prod>:PreAuthorizedClients` (a list of `{ AppId, Scopes }` in the AppHost's `appsettings.json`, like `SharedSettings:Environments`) is checked at publish against the modules' scopes; `entra-preauth.bicep` pre-authorizes each client for its scopes and the docs client for every scope. It runs whenever there's any client, prod included.
> 6. **`bootstrap.cs` role names** come from Azure's role definitions when signed in, with the built-in table as the fallback, so a role the table doesn't know shows its name rather than a GUID.
> 7. Documented, not changed: bind a small options class for HTTP resilience settings rather than the experimental `HttpStandardResilienceOptions` type; new Aspire parameters need names of letters, digits and hyphens (the `Parameters__snake_case` settings are plain configuration read by `EnvironmentProfile`).

> 2026-12-11 (phase 7e, approved after the questions on issue #9's phase 1 item 5): **template provenance**. Every generated repository gets `.boring.json` at its root: package (`Boring.Templates`), template (`boring`), version, commit, the `-n` name and the content switches (`sampleModule`, `workflows`, `ci`). `skipRestore` and the creation date are left out: neither changes the generated files. `dotnet new` exposes no template version, so `Boring.Templates.csproj` stamps `PackageVersion` and the SDK's `SourceRevisionId` into the packed file; a folder install records `0.0.0-source` and no commit. It's for a later upgrade script that regenerates the old and new versions with the same values and merges the difference. Provenance for modules added with `boring-module` is designed with that script.

> 2026-12-10 (phase 7d, approved after a grilling session on issue #9 and the Fake Survey Generator port's retrospective; extends settled authorization decisions):
> 1. **One explicit policy per endpoint**: `RequirePermission` attaches a policy of `RequireAuthenticatedUser()`, Identity.Web's `ScopeOrAppPermissionAuthorizationRequirement` and, when a user role is given, `UserRoleRequirement`. Nothing depends on `DefaultPolicy`, so a project that replaces it (for example for a second issuer) can't silently drop the scope check.
> 2. **User roles**: `RequirePermission(permission, userRole)` requires delegated callers (tokens with `scp`) to hold the scope and the role; app-only callers still need only `<permission>.All`. A role is only ever added on top of a permission. Modules declare roles in `IModule.UserRoles`, named `<Module>.<Name>`; `entra.bicep` registers them as app roles with `allowedMemberTypes: ['User']`. Assigning users stays a documented admin step.
> 3. **Audit endpoints require a user role** (`<Module>.Auditor`), because admin consent grants a delegated scope to every user in the tenant. The Orders sample, the module template and the architecture test follow this. The API docs name the role in the operation description.
> 4. **Testing**: `TestCaller` (object ID, scopes, app roles, user roles, extra claims) describes any test caller; `TestTokens.Create` and `ApiFactory.CreateClient` take it. The authorization matrix adds the user-role cases and takes an `arrangeAuthorizedCaller` hook for module-specific preconditions.
> 5. **`dev-token.cs`** gains `--claim name=value` (users only; identity and permission claims rejected) and `--user-role` (requires `--scope`).

> 2026-12-10 (phase 7c, approved after comparing with MassTransit, `docs/research/masstransit-comparison.md`; reworks settled messaging decisions):
> 1. **Write-time checks**: `Outbox.AddAsync` throws `ArgumentException` for an ordering key that's empty or over 128 characters (the `SessionId` limit) or a payload over 192 KB, one fixed limit everywhere; the `OrderingKey` column is 128.
> 2. **Send order** is `OutboxMessages.SequenceNumber` (clustered key, from a per-module SQL `SEQUENCE` taken when the row is added), not the writers' clocks. Ordered subscriptions get one aggregate's events in commit order, for events written with a change to that aggregate. `Outbox.Add` became `AddAsync`.
> 3. **Relay backoff**: a failed batch keeps the module's lock and waits the poll interval doubling to 1 minute, reset on success.
> 4. **Delayed redelivery**: on unordered subscriptions, an exception that outlasts the in-process retries, or `RetryLater` (optionally with `After`), schedules a targeted copy after the next `Messaging:RedeliveryIntervals` entry (default 1, 5, 15 minutes), then dead-letters as `retries-exhausted`; ordered subscriptions wait up to 60 s while holding the session, then abandon. `ReplayTo` is now `DeliverTo`; copies carry `RedeliveryCount`, which a replay drops. A pure `SettlementPolicy` decides and the processors carry it out; counter `starter.messaging.settled`.
> 2026-12-10: every NuGet package and local tool moved to its latest release (newer than two weeks, a recorded exception while the template is in early development; revisit before the first release) to take the .NET 11.0.1 security release; `global.json` requires SDK 11.0.101; `Microsoft.Bcl.Cryptography` is pinned to 11.0.1. Verify stays at 28.12.0 (S17).

> 2026-12-04 (approved before phase 8) — Module messaging declarations in `ModuleCatalog.All` are the source for Service Bus topology, outbox serialization and Worker dispatch. A publisher declares its event and source-generated JSON metadata. A consumer declares its typed handler on a subscription, which supplies the filter subjects. Composition validates the declarations before provisioning or dispatch. The inbox identifies a handler by consuming module and subject.

> 2026-12-04 (phase 7b, approved after the post-phase-7 review): five simplifications before phase 8.
> 1. **Shared settings** live in the AppHost's `appsettings.json` (`SharedSettings`, with overlays per app environment under `SharedSettings:Environments:<Development|Testing|Dev|Prod>`). The AppHost sets them as environment variables on every app and job; the tests load the same file. `config/shared*.json`, the App Configuration snapshot and its writer are gone, and the MigrationService has no App Configuration access (it had Data Owner, which could also write flags and runtime settings).
> 2. **No Azure Managed Redis**: nothing used the cache. HybridCache runs in memory; a Redis L2 is a documented add-on.
> 3. **The sample runtime setting**: Orders' `Runtime:Orders:FreeDeliveryThreshold`, stored on each order as `FreeDelivery` when it's placed.
> 4. **One module catalog**: each module's entry point implements `IModule`; `ModuleCatalog.All` in `src/Modules/Starter.Modules` lists each module once, and the hosts and the AppHost reference only the catalog and loop over it. `boring-module` references the catalog and prints one line; the architecture tests check the catalog by reflection.
> 5. **Contracts and the platform split**: `IIntegrationEvent` moves to `Starter.SharedKernel`, and `.Contracts` reference only SharedKernel. Host composition moves from `Starter.Modularity` to a new `Starter.Platform` that only hosts reference.
> 2026-12-03 (phase 7, approved): `boring-module` references the module from Api, Worker, MigrationService and AppHost (not ArchitectureTests, which loads modules through the hosts); the AppHost marks module references `IsAspireProjectResource=false` with one `Update` item. The printed lines cover the Worker's jobs loop and workflows line and the AppHost's `Modules.cs`, and the architecture tests check each host's own registration methods and `Modules.cs`. Audit-trail reading is shared (`Starter.Modularity.Audit.AuditTrail`); new modules start with a module-wide `GET /v1/<module>/audit`, and entries carry `entityType`/`entityId`. Locally, a topic with no subscriptions gets an emulator-only `no-subscribers` subscription (filter `1=0`).
> 2026-12-03 (phase 6 spikes, approved): Durable Task Scheduler gets a private endpoint (public access off) in both environments, Consumption SKU in both by default (Dedicated opt-in), its own Bicep in Azure (Aspire's integration is emulator-only), and Durable Task Data Contributor for the Worker; orchestrations start with a deterministic ID plus dedupe statuses (S13, S11). The Azure Monitor distro runs with `EnableTraceBasedLogsSampler = false` (an exporter bug drops logs inside spans on .NET 11), `enduser.id` on logs is a custom dimension, and monitoring resources are Bicep templates referenced by the AppHost (S12). KEDA rules (S10) and the Grafana dashboard (S15) as designed.
> 2026-12-03 (phase 5, approved): PSRule runs from `.ps-rule/analyse.ps1` with environment-scoped `SuppressionGroup`s in `.ps-rule/` (S14). Prod's App Configuration has purge protection. The smoke test is one scheduled job that deploys also start, calls the API by its in-environment name, and takes its protected path from `Smoke:ProtectedPath` (S16).
> 2026-12-03: runtime settings added (approved): operator-owned values in App Configuration under `Runtime:`, refreshed, last valid value kept on a bad edit, alert #10. Settings placement follows the decision order in `design-configuration.md`.
> 2026-12-03: App Configuration also holds shared settings, as one immutable snapshot per settings version that the MigrationService job writes during deploy (approved). Microsoft.Identity.Web keeps its default `AzureAd` section: the library has no `EntraId` convention, and Aspire's Entra ID integration injects `AzureAd__*` too.
> 2026-12-02: added source mapping, tools manifest, Dependabot, chiseled images and CodeQL (approved, from a comparison with the minimal starter template).

Status: **phases 1–7, 7b, 7c, 7d, 7e and 7f built** (`docs/build/`). Next: phase 8, the end-to-end run in Azure.

## Guiding rules
- Microsoft libraries/tools first; free OSS allowed where Microsoft has no equivalent ("pragmatic"). No commercial-licence packages (MediatR, AutoMapper, FluentAssertions, MassTransit).
- Use a Microsoft library's documented capabilities before writing our own (e.g. Microsoft.FeatureManagement); custom code only to fill documented gaps, and list those gaps.
- Azure is the only deployment target. Follow Microsoft Learn guidance (Architecture Center, ASP.NET Core docs, eShop reference app).
- Aspire wherever possible.
- Dev mirrors prod's topology; dev saves money on SKUs, not on structure. Every dev/prod difference is listed and justified in `design-environments.md`.
- Every rule in the design docs that can be checked automatically has a test or analyzer.
- Architecture is not switchable; template switches only for genuinely optional parts.

## Decided with the user
| Area | Decision |
|---|---|
| Runtime | .NET 11 (STS, GA Nov 2026; support to ~Nov 2028) |
| Architecture | Modular monolith: one API + one Worker, bounded-context modules with enforced boundaries |
| Projects per module | 2: implementation (feature folders) + `.Contracts` |
| Expected failures | Values via C# 15 unions; exhaustive switches, no catch-all arms. No Result library |
| Hosting | Azure Container Apps, workload profiles environment, VNet-integrated in dev and prod |
| Ingress | prod: internal environment (no public endpoint). dev: external environment, API restricted by IP allow rules |
| Database | Azure SQL via EF Core; one database, one schema per module |
| Messaging | Azure Service Bus + transactional outbox/inbox in Azure SQL; one topic per module, one subscription per consumer; initiating actor carried as `initiated-by` |
| Cross-module events | Always via Service Bus, never in-memory |
| Message envelope | Plain Service Bus properties (no CloudEvents). Subscription SQL filters use `sys.Label` for `ServiceBusMessage.Subject`. |
| Ordering | Opt-in per subscription via Service Bus sessions (SessionId = aggregate ID) |
| Failed messages | Unordered subscriptions: delayed redelivery as scheduled targeted copies (default 1, 5, 15 minutes), then dead-lettered as `retries-exhausted`; ordered: wait up to 60 s, then abandon. Poison dead-letters at once |
| Dead letters | Alert on any DLQ message; manual Container Apps Job replays to the original subscription only, with the redelivery schedule starting again |
| Auth | Microsoft Entra ID (workforce, single tenant), JWT bearer via Microsoft.Identity.Web; users via scopes (plus a user role where an endpoint asks for one), services via app roles; `dotnet user-jwts` locally |
| Entra app registrations | Single-file Bicep templates using the Microsoft Graph Bicep extension, added to the AppHost with `AddBicepTemplate` (`entra` + dev-only `entra-preauth`); one set per environment; scopes and app roles generated from module permission constants (role = scope + `.All`), plus user-assignable app roles from `IModule.UserRoles`; `audience` output = API client ID; deleted and purged by `teardown.cs` |
| Browser callers | None in the initial phase (no CORS) |
| Idempotency | `Idempotency-Key` required on create-style POST endpoints; records kept 24h |
| Concurrency | ETag (SQL rowversion) on reads; `If-Match` required on every state change to an existing resource (428 missing, 412 stale) |
| Settings | All in the repo, validated options, `ValidateOnStart`. Host settings in each host's `appsettings.json` + `appsettings.{Environment}.json`. Shared settings (read by more than one host) in the AppHost's `appsettings.json` (`SharedSettings`, overlays per app environment). A key is one or the other, never both (architecture test) |
| Runtime settings | Few operator-owned values changed without a deploy (e.g. notification recipients): App Configuration key-values under `Runtime:`, written by people (Data Owner) and never by deploys; refreshed every 30s; missing key = code default; read through `IRuntimeOptions<T>`, which keeps the last valid value when an edit fails validation and raises alert #10; not rolled back with revisions |
| Settings placement | Secret → Key Vault; infrastructure output → AppHost environment variables; changed by people without a deploy → App Configuration (flag or runtime setting); otherwise code-owned → host `appsettings*` or the AppHost's `SharedSettings` |
| Shared settings delivery | The AppHost sets them as environment variables on every app and job, locally and in Azure: part of each revision, rolled back with it, no refresh. Tests load the same AppHost file. App Configuration holds no shared settings |
| Environment names | Apps run as `Development` (local), `Testing` (tests), `Dev`, `Prod`; environment-name checks banned outside Hosts |
| Feature flags | Microsoft.FeatureManagement (documented capabilities first), Microsoft Feature Management schema; flags live in Azure App Configuration, toggled at runtime, never written by deploys; targeting on `oid` + groups/roles |
| Flag access | dev App Configuration: private endpoint + public access with Entra-only auth (toggle from laptop); prod: private only. ARM Private Link spike (S19) to try removing the dev exception |
| Stale flags | Build fails once a flag's `RemoveBy` date passes |
| Telemetry backend | OpenTelemetry → Aspire dashboard locally; Azure Monitor OpenTelemetry Distro → Application Insights (Entra-only ingestion) in Azure |
| Trace sampling | dev 100%; prod distro default (rate-limited, ~5 traces/s per instance) |
| Telemetry identity | `enduser.id` = caller's Entra `oid` on spans (Application Insights `user_AuthenticatedId`) and logs (a log scope value, `customDimensions["enduser.id"]`, S12), plus caller type and client app ID |
| Dashboards | Azure Monitor dashboards with Grafana, as code from the AppHost ("Starter overview") + built-ins |
| Audit trail | Per-module `AuditEntries` table written by the SaveChanges interceptor in the same transaction; automatic for aggregates (`[NotAudited]` opt-out); records actor + on-behalf-of; classified property values never stored |
| Audit storage | Normal table, insert-only for app identities (`DENY UPDATE, DELETE`); not a ledger table |
| Audit retention | prod 7 years, dev 90 days; daily `audit-retention` job; erasure by pseudonymising actor columns (`audit-erase` job) |
| Audit scope | Changes only (no read/view auditing) |
| Test framework | MSTest 4 on Microsoft.Testing.Platform; built-in `Assert` only |
| Test doubles | No mocking library; hand-written fakes + Microsoft `FakeTimeProvider` / `FakeLogger` |
| Test dependencies | Real SQL engine (the Azure SQL Database container, pinned by digest; runs on x64 and ARM64) / Service Bus emulator via Aspire.Hosting.Testing (no EF in-memory provider, no Testcontainers) |
| Architecture tests | ArchUnitNET + endpoint-metadata tests + BannedApiAnalyzers |
| Infra checks | PSRule for Azure (`Azure.Default`) on `aspire publish` output for dev and prod; blocking; justified, environment-scoped suppressions in `.ps-rule/` (S14); SARIF to code scanning. Re-evaluate/remove if noisy with false positives Aspire config can't fix |
| Load testing | Later (Azure Load Testing) |
| Deploy | `aspire deploy --environment <dev|prod> --non-interactive` from GitHub Actions (OIDC); no cached deployment state in CI; one retry for Entra replication lag; build+test on PRs |
| Deploy identity | Per-environment user-assigned managed identity with a federated credential that matches GitHub's exact environment OIDC subject, including immutable IDs where applicable. Contributor + conditioned Role Based Access Control Administrator on its resource group and Graph `Application.ReadWrite.OwnedBy`. |
| Prod gate | Manual approval (GitHub Environment required reviewers) |
| Subscriptions | One subscription, one resource group per environment |
| Network | Identical VNet, subnets, NSGs, private DNS in dev and prod (non-overlapping address spaces). Private endpoints for SQL, Key Vault, App Configuration in both; Service Bus private endpoint in prod only (needs Premium) |
| Resilience | Prod: single region, availability zones on. Dev: no zone redundancy |
| Worker | Service Bus consumers (KEDA-scaled, min 1 replica), outbox relay, long workflows (Durable Task Scheduler) |
| Schedules | Container Apps Jobs using the Worker image (`PublishAsScheduledAzureContainerAppJob`) |
| Extras | Feature flags, HybridCache (in memory; Redis L2 only when a module needs it), API versioning (Asp.Versioning) |
| Frontend | None — API only |
| Packaging | `Boring.Templates` NuGet package with `dotnet new boring`; `boring-module` generated into each repo with names baked in |
| Template switches | `--sample-module` (default on), `--workflows` (default on), `--ci github|none` — nothing else |
| Module registration | Explicit, in one place: each module's entry point implements `IModule`, and `ModuleCatalog.All` (`src/Modules/Starter.Modules`) lists it once; the hosts and the AppHost reference only the catalog and loop over it. `boring-module` prints the catalog line; architecture tests fail until every module is referenced by the catalog and listed once, and when a host references a module directly. S17: projects are added by a run-script post action (`dotnet sln add --include-references false`, so `--allow-scripts yes`), the catalog reference by the add-reference post action, from the repo root |
| Setup scripts | .NET file-based apps under `scripts/` (`bootstrap.cs`, `teardown.cs`, `dev-token.cs`); Azure + Graph SDKs, `gh` for GitHub; idempotent, `--what-if`. S18: versionless `#:package` via CPM, isolating `scripts/Directory.Build.props`, one lock file per script, LF and no BOM |
| API docs UI | Scalar on Microsoft.AspNetCore.OpenApi (on in dev, off in prod by config). OpenAPI 3.2, one document per API Explorer version group, and the exact dev SPA callback `/scalar/`. |
| Module boundaries | Architecture tests fail the build on cross-module references |
| Environments | dev and prod |
| API versioning style | URL segment (`/v1/...`), Asp.Versioning 10.x, at most two live versions |
| Sample module | Orders |

## Defaults taken (not asked)
- Minimal APIs, one endpoint group per module; built-in validation; ProblemDetails + IExceptionHandler for unexpected errors.
- No mediator library: plain handler classes registered in DI.
- Modules talk via public contracts (sync) or integration events (async), never each other's tables.
- The API never talks to Service Bus; it only writes outbox rows.
- Every endpoint declares a permission (architecture test); fallback policy requires an authenticated caller. `RequirePermission` attaches one explicit policy per endpoint and can add a user role that delegated callers must also hold. Audit reads need a separate per-module audit permission and, for delegated callers, the module's `Auditor` user role.
- OpenAPI document generated at build time and committed; CI fails on drift. Integration-event JSON Schemas committed; CI fails on breaking changes.
- Built-in rate limiting per caller and 30s request timeouts.
- One user-assigned managed identity per compute resource, explicit least-privilege role assignments.
- Smoke tests run as a Container Apps Job inside the environment (after each deploy and every 5 minutes): health + 401-without-token check. One scheduled job, started on demand after deploys; it calls the API by its in-environment name (S16).
- Migrations applied by a dedicated migration service in Aspire locally and a Container Apps Job in Azure; migrations must be backward compatible. S05: `aspire deploy` doesn't run manual jobs or honour `WaitForCompletion`; a custom `run-migrations` pipeline step runs the job before the apps' container app steps and stops the rollout on failure.
- App Configuration: Developer tier in dev (Free has no Private Link), Standard in prod; access keys disabled. The API, the Worker and the jobs get Data Reader; the migration identity gets no access.
- Logging via source-generated `[LoggerMessage]` only; personal data redacted with Microsoft.Extensions.Compliance.Redaction; console logging off in Azure.
- Custom metrics for the messaging path (outbox pending/age, handled by outcome, duration); low-cardinality dimensions from an allow-list.
- Ten alerts as code, each with a runbook entry; dev Log Analytics daily cap, no cap in prod.
- Feature-flag evaluations traced via the `Microsoft.FeatureManagement` ActivitySource added to OpenTelemetry.
- Managed identity everywhere; no connection-string secrets, no client secrets; Key Vault only when a third-party secret appears.
- Central Package Management (shared with scripts), NuGet lock files, .slnx, Directory.Build.props, nullable on, warnings as errors, built-in analyzers.
- `NuGet.config` with package source mapping: nuget.org only, every package mapped to it (phase 2). NuGet auditing stays on the SDK default (all packages, `low` and up; warnings as errors fail the build).
- Pinned `.config/dotnet-tools.json` for `dotnet-ef` and the Aspire CLI; `dotnet tool restore` first (phase 4).
- Dependabot for NuGet, GitHub Actions and the .NET SDK with a 14-day `cooldown`, matching the two-week rule (phase 5, `--ci github`).
- Container images from SDK container publishing on Ubuntu 26.04 (`resolute-chiseled-extra`), non-root (phase 3).
- CodeQL for C# on PRs, `main` and weekly, results in code scanning, not merge-blocking at first (phase 5, `--ci github`).
- Code coverage reported on PRs, not gated.
- Template tested per switch combination + Microsoft TemplateVerifier snapshots, with an in-repo directory verifier (MSTest `Assert`); Verify pinned at 28.12.0 (MIT) because Verify 33+ is under a maintenance-fee EULA (S17).

## Findings (research, Dec 2026 — re-verify during spikes)
- .NET 11 GA Nov 10 2026 (STS, 2 years); .NET 10 remains LTS (support ends around the same time). Aspire 17 shipped Nov 2026; much of this research cites Aspire 13.x docs.
- Private networking is supported by Aspire: `Aspire.Hosting.Azure.Network` (since Aspire 13.2) models VNets, subnets, NSGs, NAT gateways and private endpoints in the AppHost.
- A Service Bus private endpoint forces the Premium SKU.
- Azure SQL with a private endpoint: Aspire runs its deployment script inside the VNet via Azure Container Instances.
- Container Apps Jobs APIs in Aspire are stable (non-experimental) since 13.4.
- C# 15 unions compile to structs; a default union holds null and throws `SwitchExpressionException` in a switch — never return `default`.
- Container Apps KEDA scale rules for Service Bus support managed identity (`identity` property).
- Opt-in ordering requires a single active outbox relay per module (SQL app lock), otherwise competing relays can reorder events.
- Ordering by the writer's clock lets API replicas' clock skew reorder one aggregate's events; an `IDENTITY` column doesn't fix it either, because EF inserts several rows in one `MERGE` and SQL Server doesn't guarantee identity order there. A `SEQUENCE` read when each row is added does (2026-12-10).
- Abandoning a Service Bus message makes it available again at once, so `MaxDeliveryCount` deliveries happen within seconds; a delay needs a scheduled message (or holding the lock). The emulator supports scheduled messages (verified 2026-12-10).
- Aspire's deployment state cache stores prompted values (possibly secrets) in plain text — don't cache it in CI. `--clear-cache --non-interactive` had a known issue (cancels when state exists).
- A Container Apps environment's network type and subnet size can't be changed after creation.
- Container Apps IP restrictions: all rules must be the same type (allow or deny); internal environments accept private addresses only.
- Private endpoints are billed per hour + per GB processed — small but not free.
- App Configuration Free tier has no Private Link; Developer tier allows 1 private endpoint.
- Deploying App Configuration key-values to a private-only store through ARM needs Azure Resource Management Private Link (plus pass-through auth / private-link delegation). (Shared settings went through a snapshot written from inside the VNet for that reason until 2026-12-04; they're now environment variables from the AppHost.)
- App Configuration snapshots are immutable and can't be deleted, only archived. Archived snapshots expire after the retention period (default 7 days on Free/Developer, 30 on Standard/Premium). The limit is 1 MB per snapshot, with total snapshot storage of 500 MB on Developer and 1 GB on Standard. The provider loads one with `SelectSnapshot(name)`, which stops it from loading the default unlabelled key-values. Creating a snapshot needs `snapshots/write` + `keyvalues/read` (Data Owner).
- Microsoft.Identity.Web 4.18 defaults to the `AzureAd` configuration section. The name is only a parameter, and the library has no `EntraId` default or alias. Aspire 17's Entra ID integration (`Aspire.Hosting.Azure.EntraId`, preview) injects `AzureAd__*` into .NET projects.
- App Configuration emulator exists and Aspire can run it (`RunAsEmulator()`).
- Microsoft.FeatureManagement: flags readable from any `IConfiguration` source; default refresh 30s; default ASP.NET Core targeting accessor uses `Identity.Name` + role claims (we supply an Entra `oid`/groups accessor); evaluations emit `FeatureFlag` events on the `Microsoft.FeatureManagement` ActivitySource; no documented minimal API gate or flag lifecycle features.
- Azure Monitor Distro uses rate-limited sampling by default (5 traces/s); supports Entra auth via `Credential`.
- ASP.NET Core 11 emits OpenTelemetry semantic-convention HTTP server spans natively.
- Azure Monitor dashboards with Grafana: free, in the portal, dashboards are Azure resources deployable via ARM/Bicep.
- Azure SQL append-only ledger tables block updates/deletes for everyone and can't have old rows deleted or be reverted to normal tables — rejected for audit because of retention/erasure.
- S09 verified Scalar renders OpenAPI 3.2 and completes a simulated authorization-code exchange with PKCE. Live Entra sign-in is verified separately in S04.
- S09 replaced `Asp.Versioning.OpenApi` with ASP.NET Core 11's document-name resolver because the released Asp.Versioning integration still requires OpenAPI.NET 2.x. Asp.Versioning HTTP and API Explorer carry API versioning and supply the version groups.
- Microsoft Graph Bicep extension is GA since July 2025; v1.0 types at `br:mcr.microsoft.com/bicep/extensions/microsoftgraph/v1.0:1.0.0`. No password credentials supported.
- Automating app role assignments to other identities needs a broad Graph permission — kept out of the pipeline.
- S04: Entra rejects a scope and an app role with the same value, and rejects pre-authorising a scope in the request that adds it. v2 tokens carry the client ID as `aud`. An `EndpointReference` passed to a Bicep template that the same resource depends on deadlocks `aspire deploy`. `aspire publish` drops Bicep modules and non-string template parameters.
- EF Core guidance recommends testing against the production database system rather than the in-memory provider.
- S08 verified one SQL container per test assembly using a SQL-only test AppHost and `DistributedApplicationTestingBuilder.CreateAsync<TEntryPoint>()` on Aspire 17. The parameterless builder failed to find AppHost metadata in the standalone test project.
- The Service Bus emulator has functional differences from the cloud service — sessions/DLQ/filter behaviour to be confirmed in a spike.
- PSRule for Azure analyses Bicep directly (Bicep file expansion) via the `microsoft/ps-rule` GitHub Action and can emit SARIF. S14: its `.bicepparam` expansion loses most of Aspire's `main.bicep`, so the template compiles to ARM JSON and expands with generated parameters in a script.
- `dotnet new`'s "add project to solution" post action has a reported issue with `.slnx` files; `dotnet sln add` itself supports `.slnx`.
- .NET file-based apps (`dotnet file.cs`): `#:package` without versions works with central package management; implicit build files in parent folders apply to every file-based app beneath them; shebang needs LF and no BOM; `#:include`/`#:ref` need .NET 11.

## Design docs (this folder)
- `design-solution-layout.md` — solution layout, module anatomy, failure handling
- `design-messaging.md` — outbox → Service Bus → inbox flow, topology, ordering, failures, replay, actor propagation
- `design-environments.md` — dev vs prod, network topology, identity, CI/CD
- `design-api-pipeline.md` — auth, Entra-as-Bicep, versioning, OpenAPI, validation, errors, idempotency, concurrency
- `design-testing.md` — test layers, tooling, architecture/contract tests, PSRule, CI
- `design-configuration.md` — settings, environment names, feature flags, secrets
- `design-observability.md` — traces, metrics, logs, alerts, Grafana dashboards, cost controls
- `design-audit.md` — business audit trail
- `design-template.md` — template packaging, switches, module template, setup scripts, template testing
- `../spikes/spike-plan.md` — spikes ordered by risk
