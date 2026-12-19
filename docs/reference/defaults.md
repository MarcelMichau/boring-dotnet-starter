# Decisions and defaults

Use this summary to check the generated behaviour. Follow the [architecture overview](../concepts/overview.md) for explanations or the [platform constraints](platform.md) for dependencies on Azure and .NET behaviour.

## Decisions at a glance

| Area | Decision |
| --- | --- |
| Runtime | .NET 11 (STS, GA Nov 2026; support to about Nov 2028) |
| Architecture | Modular monolith: one API and one Worker, bounded-context modules; architecture tests fail the build on cross-module references. Orders is the sample module |
| Projects per module | Two: the implementation (feature folders) and `.Contracts` |
| Expected failures | Values as C# 15 unions, exhaustive switches, no catch-all arms, no Result library ([ADR 0015](../adr/0015-model-expected-failures-as-unions.md)) |
| Hosting | Azure Container Apps, workload profiles environment, VNet-integrated in dev and prod |
| Azure resource names | `{CAF abbreviation}-{app}-{env}[-{component}]`, plus a four-character resource-group suffix on globally unique types; `{app}` is `--azure-short-name` or the solution name, at most 11 characters; container apps and jobs keep their Aspire names ([ADR 0030](../adr/0030-name-azure-resources-with-caf-abbreviations.md)) |
| Ingress | prod: internal environment, no public endpoint. dev: external environment, API restricted by IP allow rules |
| Database | Azure SQL through EF Core; one database, one schema per module |
| Messaging | Azure Service Bus with a transactional outbox and inbox in Azure SQL; one topic per module, one subscription per consumer; the initiating actor carried as `initiated-by` ([ADR 0001](../adr/0001-commit-business-changes-and-message-state-together.md), [ADR 0028](../adr/0028-build-messaging-on-the-service-bus-sdk.md)) |
| Cross-module events | Always through Service Bus, never in memory |
| Message envelope | Plain Service Bus properties (no CloudEvents). Subscription SQL filters use `sys.Label` for `ServiceBusMessage.Subject` |
| Ordering | Opt-in per subscription through Service Bus sessions (`SessionId` = aggregate ID) |
| Failed messages | Unordered subscriptions: delayed redelivery as scheduled targeted copies (default 1, 5, 15 minutes), then dead-lettered as `retries-exhausted`. Ordered: wait up to 60 s, then abandon. Poison dead-letters at once |
| Dead letters | Alert on any DLQ message; a manual Container Apps Job replays to the original subscription only, with the redelivery schedule starting again |
| Auth | Microsoft Entra ID (workforce, single tenant), JWT bearer through Microsoft.Identity.Web. Users through scopes (plus a user role where an endpoint asks for one), services through app roles; `dotnet user-jwts` locally |
| Entra app registrations | Single-file Bicep templates using the Microsoft Graph Bicep extension, added with `AddBicepTemplate` (`entra` and `entra-preauth`), one set per environment. Scopes and app roles come from module permission constants (role = scope + `.All`), plus user-assignable app roles from `IModule.UserRoles`. The `audience` output is the API client ID. `teardown.cs` deletes and purges them ([ADR 0013](../adr/0013-register-entra-applications-as-bicep.md)) |
| Browser callers | None (no CORS) |
| Idempotency | `Idempotency-Key` required on create-style POST endpoints; records kept 24 hours |
| Concurrency | ETag (SQL rowversion) on reads; `If-Match` required on every state change to an existing resource (428 missing, 412 stale) |
| Settings | All in the repo, validated options, `ValidateOnStart`. Host settings in each host's `appsettings.json` and `appsettings.{Environment}.json`. Shared settings (read by more than one host) in the AppHost's `appsettings.json` (`SharedSettings`, with overlays per app environment). A key is one or the other, never both (architecture test) |
| Runtime settings | A few operator-owned values changed without a deploy: App Configuration key-values under `Runtime:`, written by people (Data Owner) and never by deploys. Refreshed every 30 s; a missing key means the code default. Read through `IRuntimeOptions<T>`, which keeps the last valid value when an edit fails validation and raises alert #10. Not rolled back with revisions |
| Settings placement | Secret → Key Vault. Infrastructure output → AppHost environment variables. Changed by people without a deploy → App Configuration (flag or runtime setting). Otherwise code-owned → host `appsettings*` or the AppHost's `SharedSettings` |
| Shared settings delivery | The AppHost sets them as environment variables on every app and job, locally and in Azure: part of each revision, rolled back with it, no refresh. Tests load the same AppHost file. App Configuration holds no shared settings ([ADR 0002](../adr/0002-bind-configuration-at-the-host-boundary.md)) |
| Environment names | Apps run as `Development` (local), `Testing` (tests), `Dev` and `Prod`. Environment-name checks are banned outside Hosts |
| Feature flags | Microsoft.FeatureManagement with the Microsoft Feature Management schema. Flags live in Azure App Configuration, are toggled at runtime and are never written by deploys. Targeting on `oid` plus groups and roles |
| Flag access | dev App Configuration: private endpoint plus public access with Entra-only auth (toggle from a laptop). prod: private only |
| Stale flags | The build fails once a flag's `RemoveBy` date passes |
| Telemetry backend | OpenTelemetry → the Aspire dashboard locally; Azure Monitor OpenTelemetry Distro → Application Insights (Entra-only ingestion) in Azure ([ADR 0021](../adr/0021-entra-only-telemetry-ingestion-with-unsampled-logs.md)) |
| Trace sampling | dev 100%; prod the distro default (rate-limited, about 5 traces/s per instance). Logs aren't sampled |
| Telemetry identity | `enduser.id` = the caller's Entra `oid` on spans (Application Insights `user_AuthenticatedId`) and on logs (`customDimensions["enduser.id"]`), plus caller type and client app ID |
| Dashboards | Azure Monitor dashboards with Grafana, as code from the AppHost ("Starter overview"), plus the built-ins ([ADR 0024](../adr/0024-deploy-grafana-dashboards-as-bicep.md)) |
| Audit trail | A per-module `AuditEntries` table written by the SaveChanges interceptor in the same transaction. Automatic for aggregates (`[NotAudited]` opts out). Records the actor and on-behalf-of. Classified property values are never stored |
| Audit storage | A normal table, insert-only for app identities (`DENY UPDATE, DELETE`); not a ledger table |
| Audit retention | prod 7 years, dev 90 days; daily `audit-retention` job; erasure by pseudonymising actor columns (`audit-erase` job) |
| Audit scope | Changes only (no read auditing) |
| Test framework | MSTest 4 on Microsoft.Testing.Platform; built-in `Assert` only |
| Test doubles | No mocking library; hand-written fakes plus Microsoft `FakeTimeProvider` and `FakeLogger` |
| Test dependencies | A real SQL engine (the Azure SQL Database container, pinned by digest; runs on x64 and ARM64) and the Service Bus emulator through Aspire.Hosting.Testing. No EF in-memory provider, no Testcontainers ([ADR 0016](../adr/0016-test-messaging-against-the-service-bus-emulator.md), [ADR 0017](../adr/0017-share-one-sql-container-per-test-assembly.md)) |
| Architecture tests | ArchUnitNET, endpoint-metadata tests and BannedApiAnalyzers |
| NuGet audit | [Restore fails on low through critical advisories](verification.md#nuget-package-auditing) in direct and transitive project and script dependencies |
| Infra checks | PSRule for Azure (`Azure.Default`) on `aspire publish` output for dev and prod; blocking; justified, environment-scoped suppressions in `.ps-rule/`; SARIF to code scanning ([ADR 0023](../adr/0023-check-infrastructure-with-psrule.md)) |
| Load testing | Not included (Azure Load Testing is the candidate) |
| Deploy | `aspire deploy --environment <dev\|prod> --non-interactive` from GitHub Actions (OIDC); no cached deployment state in CI; one retry for Entra replication lag; build and test on PRs ([ADR 0010](../adr/0010-deploy-from-ci-without-cached-state.md)) |
| Deploy identity | A user-assigned managed identity per environment with a federated credential matching GitHub's exact environment OIDC subject. Contributor plus conditioned Role Based Access Control Administrator on its resource group, and Graph `Application.ReadWrite.OwnedBy` ([ADR 0012](../adr/0012-deploy-as-a-managed-identity-with-oidc.md)) |
| Prod gate | Manual approval (GitHub Environment required reviewers) |
| Environments and subscriptions | dev and prod: one subscription, one resource group per environment |
| Network | Identical VNet, subnets, NSGs and private DNS in dev and prod (non-overlapping address spaces). Private endpoints for SQL, Key Vault, App Configuration and Durable Task Scheduler in both; Service Bus private endpoint in prod only (needs Premium) ([ADR 0011](../adr/0011-declare-the-network-in-the-apphost.md)) |
| Resilience | Prod: single region, availability zones on. Dev: no zone redundancy ([ADR 0020](../adr/0020-zone-redundancy-in-prod.md)) |
| Worker | Service Bus consumers (KEDA-scaled, min 1 replica), the outbox relay, long workflows on Durable Task Scheduler ([ADR 0019](../adr/0019-scale-the-worker-with-keda-and-managed-identity.md), [ADR 0022](../adr/0022-run-workflows-on-durable-task-scheduler.md)) |
| Schedules | Container Apps Jobs using the Worker image (`PublishAsScheduledAzureContainerAppJob`) |
| Caching | HybridCache in memory; a Redis L2 only when a module needs it |
| Frontend | None: API only |
| Packaging | The `Boring.Templates` NuGet package with `dotnet new boring`; `boring-module` generated into each repo with names baked in |
| Template switches | `--sample-module` (default on), `--workflows` (default on), `--ci github\|none`; nothing else. `--azure-short-name` is a naming value, not a switch |
| Module registration | Explicit: each module's `IModule` entry point is listed once in `ModuleCatalog.All`, which the hosts and the AppHost loop over; `boring-module` prints the line to add, and architecture tests fail until it's there ([ADR 0008](../adr/0008-compose-modules-and-jobs-from-explicit-declarations.md), [ADR 0026](../adr/0026-add-modules-with-a-generated-item-template.md)) |
| Setup scripts | .NET file-based apps under `scripts/` (`bootstrap.cs`, `teardown.cs`, `dev-token.cs`); Azure and Graph SDKs, `gh` for GitHub; idempotent, `--what-if`. Versionless `#:package` through central package management, an isolating `scripts/Directory.Build.props`, one lock file per script, LF and no BOM ([ADR 0027](../adr/0027-write-scripts-as-file-based-apps.md)) |
| API docs UI | Scalar on Microsoft.AspNetCore.OpenApi (on in dev, off in prod by config). OpenAPI 3.2, one document per API Explorer version group, and the exact dev SPA callback `/scalar/` ([ADR 0018](../adr/0018-generate-versioned-openapi-with-aspnet-core.md)) |
| API versioning style | URL segment (`/v1/...`), Asp.Versioning 10.x, at most two live versions |

## Defaults

These defaults apply unless the generated solution overrides them.

- Minimal APIs, one endpoint group per module; built-in validation; ProblemDetails and `IExceptionHandler` for unexpected errors.
- No mediator library: plain handler classes registered in DI.
- Modules talk through public contracts (sync) or integration events (async), never through each other's tables.
- The API never talks to Service Bus; it only writes outbox rows.
- Every endpoint declares a permission (architecture test); the fallback policy requires an authenticated caller. `RequirePermission` attaches one explicit policy per endpoint and can add a user role that delegated callers must also hold, or leave out the app role for delegated-only endpoints. Audit reads need a separate per-module audit permission and, for delegated callers, the module's `Auditor` user role.
- The OpenAPI document is generated at build time and committed; CI fails on drift. Integration-event JSON Schemas are committed; CI fails on breaking changes.
- Built-in rate limiting per caller and 30 s request timeouts.
- One user-assigned managed identity per compute resource, with explicit least-privilege role assignments.
- Smoke tests run as one scheduled Container Apps Job inside the environment, every 5 minutes and on demand after each deploy: health plus a 401-without-token check. The job calls the API by its in-environment name ([ADR 0025](../adr/0025-run-smoke-tests-as-one-scheduled-job.md)).
- Migrations are applied by a dedicated migration service: in Aspire locally, and as a Container Apps Job in Azure that a `run-migrations` pipeline step runs before the apps roll out. Migrations must be backward compatible ([ADR 0014](../adr/0014-run-migrations-as-a-job-before-rollout.md)).
- App Configuration: Developer tier in dev (Free has no Private Link), Standard in prod; access keys disabled; purge protection in prod. The API, the Worker and the jobs get Data Reader; the migration identity gets no access.
- Logging through source-generated `[LoggerMessage]` only; personal data redacted with Microsoft.Extensions.Compliance.Redaction; console logging off in Azure.
- Custom metrics for the messaging path (outbox pending and age, handled by outcome, duration); low-cardinality dimensions from an allow-list.
- Ten alerts as code, each with a runbook entry; a daily cap on dev's Log Analytics, none in prod.
- Feature-flag evaluations are traced through the `Microsoft.FeatureManagement` ActivitySource.
- Managed identity everywhere; no connection-string secrets, no client secrets; Key Vault only when a third-party secret appears.
- Central Package Management (shared with scripts), NuGet lock files, `.slnx`, `Directory.Build.props`, nullable on, warnings as errors, built-in analyzers.
- `NuGet.config` with package source mapping: nuget.org only, every package mapped to it. NuGet auditing stays on the SDK default (all packages, `low` and up; warnings as errors fail the build).
- A pinned `.config/dotnet-tools.json` for `dotnet-ef`, the Aspire CLI, ReportGenerator and ReSharper's command-line tools (InspectCode, advisory); `dotnet tool restore` first.
- Dependabot for NuGet, GitHub Actions and the .NET SDK with a 14-day `cooldown`, matching the two-week rule (`--ci github`).
- Container images from SDK container publishing on Ubuntu 26.04 (`resolute-chiseled-extra`), non-root.
- CodeQL for C# on PRs, on `main` and weekly, with results in code scanning; not merge-blocking (`--ci github`).
- Code coverage reported on PRs, not gated.
- The template is tested with all eight switch combinations. Microsoft TemplateVerifier snapshots cover the same combinations with an in-repo directory verifier (MSTest `Assert`). Verify is pinned at 28.12.0 (MIT), because Verify 33 and later are under a maintenance-fee EULA.
- Template provenance: every generated repository records `.boring.json`, and every added module records `.boring-module.json`. Shipped migrations are never edited; a building-block schema change is a new migration plus a recipe in `CHANGELOG.md`.
