# Spike plan — Boring .NET Starter (2026-12-02)

The design is complete (see `docs/design/`). Before building the template, these spikes prove the assumptions the design rests on. They're ordered by **risk**: how much of the design would have to change if the spike fails.

## How to run the spikes
- **One spike = one folder** under `spikes/Sxx-short-name/` with the smallest AppHost / project that proves the point. Throwaway code; don't polish it.
- **Record the result** in `docs/spikes/results/Sxx-short-name.md` using the template at the bottom: outcome (pass / partial / fail), evidence (commands, output, screenshots of portal state), and any proposed design change.
- **Design changes need the user's approval.** A failed spike proposes the fallback listed below (or a better one); update the affected design doc and `docs/design/decisions.md` only after the user agrees.
- **Azure spikes run in the user's personal subscription**, in throwaway resource groups named `rg-spike-<nn>`. Tear down after each spike (`aspire destroy` / delete the resource group). Confirm cost-bearing SKUs (Service Bus Premium, zone redundancy, Dedicated Durable Task Scheduler) with the user before creating them, and keep them up only as long as needed.
- **Verify current docs first.** The design was researched in Dec 2026 against Aspire 13.x docs; Aspire 17 has since shipped. Check API names against current Microsoft Learn / aspire.dev before writing code, and record any differences.
- Use the latest stable .NET 11 SDK and Aspire CLI.

## Overview
| # | Spike | Risk | Needs Azure | Depends on |
|---|---|---|---|---|
| S01 | Stateless `aspire deploy` from CI | Critical | Yes | — |
| S02 | Network topology via Aspire (dev + prod shapes) | Critical | Yes | S01 |
| S03 | Deploy identity: managed identity + OIDC + constrained RBAC | Critical | Yes | S01 |
| S04 | Entra app registrations as Bicep under `aspire deploy` | Critical | Yes | S03 |
| S05 | Migrations complete before new revisions go live | High | Yes | S01 |
| S06 | C# 15 unions + minimal APIs + warnings-as-errors | High | No | — |
| S07 | Service Bus emulator fidelity (sessions, DLQ, SQL filters) | High | No | — |
| S08 | Aspire testing builder: SQL-only fixture | Medium | No | — |
| S09 | Asp.Versioning 10 + OpenAPI 3.1 pin + Scalar on .NET 11 | Medium | No | — |
| S10 | KEDA Service Bus scale rules with managed identity | Medium | Yes | S02 |
| S11 | Zone redundancy settings from the AppHost | Medium | Yes | S02 |
| S12 | Application Insights Entra-only ingestion with user-assigned identity | Medium | Yes | S01 |
| S13 | Durable Task Scheduler: emulator in Aspire + private endpoint support | Medium | Partly | S02 |
| S14 | PSRule for Azure over `aspire publish` output | Medium | No | S02 (publish output) |
| S15 | Grafana dashboards as code from the AppHost | Low | Yes | S12 |
| S16 | Smoke-test job with schedule + manual trigger | Low | Yes | S01 |
| S17 | `dotnet new` post actions (.slnx, add reference, nested template) | Low | No | — |
| S18 | File-based app scripts with central package management | Low | No | — |
| S19 | ARM Private Link for App Configuration (optional) | Optional | Yes | S02 |

Suggested order: **S06, S07, S08, S09** (local, fast, no cost) in parallel with **S01 → S03 → S04 → S02 → S05**, then the rest.

---

## S01 — Stateless `aspire deploy` from CI
**Why it matters**: the whole delivery model is `aspire deploy --environment <env> --non-interactive` from GitHub Actions with no cached deployment state (Aspire's state cache stores prompted values in plain text).
**Must prove**
1. A fresh GitHub-hosted runner with no `~/.aspire/deployments` state deploys with **no prompts**, all inputs from env vars: `Azure__SubscriptionId`, `Azure__Location`, `Azure__ResourceGroup`, `Azure__TenantId`, `Parameters__*`.
2. A **second run** from another fresh runner reuses the existing resources: unchanged resource IDs, no data loss (e.g. a SQL row written after run 1 survives run 2). ARM may reapply the templates (criterion revised after S01, user-approved 2026-12-02).
3. `--environment dev` and `--environment prod` from the same AppHost produce separately named resources in separate resource groups, and `builder.Environment.EnvironmentName` reflects the flag.
4. Login via `azure/login` with OIDC works with Aspire's default credential source in CI.
**How**: minimal AppHost (ACA environment + one API project + Azure SQL), GitHub workflow with OIDC, run twice.
**Fallback if it fails**: commit a non-secret deployment state file per environment, or generate Bicep with `aspire publish` and deploy it with `az deployment group create` + image push steps (losing some of `aspire deploy`'s convenience).
**Affects**: `design-environments.md` (CI/CD).

## S02 — Network topology via Aspire
**Why it matters**: dev and prod must share an identical custom VNet topology; the Container Apps environment's network type and subnet size can't be changed after creation.
**Must prove** (with `Aspire.Hosting.Azure.Network`, deployed by `aspire deploy` from a GitHub-hosted runner outside the VNet)
1. Custom VNet + subnets (`aca` /23 delegated, `private-endpoints` /24, `deployment-scripts` /27) + NSGs.
2. **Workload-profiles** ACA environment, **external** (dev shape) and **internal** (prod shape).
3. Private endpoints + private DNS zones for Azure SQL, Key Vault, App Configuration (Developer tier), Azure Managed Redis; public network access disabled on each.
4. Prod shape only: Service Bus **Premium** with private endpoint.
5. Dev shape only: App Configuration with private endpoint **and** public access (Entra-only, access keys disabled); Service Bus Standard public.
6. API ingress IP allow rules (dev).
7. Azure SQL with private endpoint: Aspire's in-VNet deployment script (ACI) runs in the `deployment-scripts` subnet and succeeds.
8. The deployed API reaches SQL/Key Vault/App Configuration/Redis over private endpoints.
**How**: one AppHost with an `EnvironmentProfile` switch; deploy dev shape, then prod shape (prod shape briefly — Service Bus Premium is costly).
**Fallback if it fails**: hand-written Bicep modules for the missing pieces added via `AddBicepTemplate` / `ConfigureInfrastructure`; worst case, a separate network Bicep deployed by the bootstrap script with the AppHost referencing existing resources.
**Affects**: `design-environments.md`.

## S03 — Deploy identity: managed identity + OIDC + constrained RBAC
**Must prove**
1. A **user-assigned managed identity** with a GitHub OIDC **federated credential** matching the repository's exact environment subject can log in from GitHub Actions and run `aspire deploy`. On the spike repository the subject includes the immutable owner and repository IDs.
2. **Contributor** + **Role Based Access Control Administrator** with a **condition** limiting assignable roles to exactly those the AppHost grants is sufficient for `aspire deploy` (which creates role assignments for app identities).
3. The Graph app role `Application.ReadWrite.OwnedBy` can be assigned to the managed identity's service principal.
**Fallback if it fails**: app registration + federated credential as the deployer; unconditioned User Access Administrator scoped to the resource group (document the trade-off).
**Affects**: `design-environments.md`, `design-template.md` (bootstrap script).

## S04 — Entra app registrations as Bicep under `aspire deploy`
**Must prove**
1. `AddBicepTemplate` with `extension 'br:mcr.microsoft.com/bicep/extensions/microsoftgraph/v1.0:1.0.0'` declared **inline** (no `bicepconfig.json`) compiles and deploys under `aspire deploy`.
2. Running as the S03 managed identity with only `Application.ReadWrite.OwnedBy`, it **creates** the API application + service principal and **updates** them on redeploy (e.g. adding a scope).
3. Scopes and app roles generated from a C# permission list (AppHost passes them as a template parameter).
4. The tenant's app ID URI policy accepts our `identifierUris` format (try `api://<uniqueName>`; fall back to `api://{appId}` pattern).
5. Outputs (`tenantId`, `apiClientId`, `audience`) flow into the API's environment variables.
6. Dev-only docs client with SPA redirect URI from the API's endpoint — no dependency cycle.
**Fallback if it fails**: create app registrations in `scripts/bootstrap.cs` (Microsoft Graph SDK) and pass IDs to the AppHost as parameters.
**Affects**: `design-api-pipeline.md`, `design-environments.md`.

## S05 — Migrations complete before new revisions go live
**Must prove**: during `aspire deploy`, the MigrationService (manual-trigger Container Apps Job) runs to completion **before** new API/Worker revisions receive traffic; a failing migration stops the rollout.
**Options to try, in order**: (1) `WaitForCompletion` honoured by `aspire deploy`; (2) a custom `aspire do` pipeline step between provisioning and compute deployment; (3) a workflow step that starts the job with `az containerapp job start` and waits, before a second `aspire deploy` phase.
**Fallback**: EF Core migration bundle run by the workflow against SQL — needs network line-of-sight to a private SQL, so prefer the job-based options.
**Affects**: `design-environments.md`, `design-solution-layout.md`.

## S06 — C# 15 unions + minimal APIs + warnings-as-errors
**Must prove**
1. `union CancelOrderResult(CancelledOrder, NotFoundError, ConflictError, PreconditionFailedError)` returned from a handler; the endpoint's exhaustive `switch` to `TypedResults` compiles with no catch-all arm.
2. Adding a case produces a warning that fails the build with `TreatWarningsAsErrors`.
3. The endpoint's OpenAPI metadata still lists all responses (`.ProducesProblem(...)`).
4. Domain-method unions (`union CancelOutcome(OrderCancelled, ConflictError)`) with implicit conversions read naturally in practice.
**Fallback**: closed hierarchies (also C# 15) or a small hand-written result type in SharedKernel.
**Affects**: `design-solution-layout.md`.

## S07 — Service Bus emulator fidelity
**Must prove** (Aspire `RunAsEmulator()`, topology declared in the AppHost)
1. Topics + subscriptions with **SQL filters** on `Subject`, including `AND (ReplayTo IS NULL OR ReplayTo = 'billing')`.
2. **Sessions** (`RequiresSession`) with `ServiceBusSessionProcessor`: ordered handling per session.
3. **Dead-lettering**: explicit dead-letter with reason; `MaxDeliveryCount` exceeded → DLQ; reading from the DLQ.
4. **Duplicate detection** on a topic.
**Fallback**: anything unsupported is tested against the dev environment in a separate, opt-in test category.
**Affects**: `design-testing.md`.

## S08 — Aspire testing builder: SQL-only fixture
**Must prove**: `DistributedApplicationTestingBuilder.Create()` (no AppHost type) starting only a SQL Server resource, shared across an MSTest assembly (`[AssemblyInitialize]`), with module migrations applied; `WebApplicationFactory<Program>` pointing at it; parallel test classes with unique data.
**Fallback**: a minimal test-only AppHost project containing just SQL Server.
**Affects**: `design-testing.md`.

## S09 — Asp.Versioning 10 + OpenAPI 3.1 + Scalar on .NET 11
**Must prove**: Asp.Versioning 10.x (`Asp.Versioning.Http`, `.Mvc.ApiExplorer`, `.OpenApi`) works on .NET 11 with one document per version; the document can be pinned to OpenAPI **3.1**; Scalar renders it with Entra auth-code + PKCE; build-time generation (`Microsoft.Extensions.ApiDescription.Server`) writes `openapi/v1.json`. Also check whether Scalar now renders 3.2 (if so, drop the pin).
**Fallback**: emit 3.0; or Swagger UI (renders 3.2) for the dev docs UI.
**Affects**: `design-api-pipeline.md`.

## S10 — KEDA Service Bus scale rules with managed identity
**Must prove**: from the AppHost (`PublishAsAzureContainerApp` customisation), the Worker gets one `azure-servicebus` scale rule per subscription using the `identity` property (user-assigned identity, no connection string), and scales out under backlog; `minReplicas = 1`.
**Fallback**: CPU/memory-based scaling plus a fixed higher minimum.
**Affects**: `design-messaging.md`, `design-environments.md`.

## S11 — Zone redundancy from the AppHost
**Must prove**: zone redundancy settable from the AppHost for the ACA environment, Azure SQL (General Purpose provisioned), Service Bus Premium and Azure Managed Redis (HA). Check region support for the user's chosen region.
**Fallback**: `ConfigureInfrastructure` overrides or a small Bicep override per resource.
**Affects**: `design-environments.md`.

## S12 — Application Insights Entra-only ingestion
**Must prove**: Application Insights with local auth disabled; apps use the Azure Monitor OpenTelemetry Distro with `Credential` = their user-assigned managed identity (*Monitoring Metrics Publisher*); traces, metrics and logs arrive; `service.name` = Aspire resource name; health checks excluded; `enduser.id` set.
**Fallback**: keep local auth enabled but restrict ingestion network-wise (documented trade-off).
**Affects**: `design-observability.md`.

## S13 — Durable Task Scheduler
**Must prove**: (1) the Durable Task Scheduler emulator runs as an Aspire resource locally and in system tests; (2) the Worker hosts orchestrations against it and against Azure with managed identity; (3) whether DTS supports private endpoints (if not, it stays public with managed identity — already the documented fallback).
**Fallback**: the `--workflows` switch defaults to off until the integration is solid.
**Affects**: `design-environments.md`, `design-template.md`.

## S14 — PSRule for Azure over `aspire publish` output
**Must prove**: `aspire publish --environment dev|prod` output can be analysed by the `microsoft/ps-rule` action with Bicep expansion (supplying Aspire's generated parameters, e.g. via a generated `.bicepparam` with CI defaults); Graph extension resources excluded if needed; SARIF upload works; the noise level with `Azure.Default` is manageable with justified suppressions.
**Review condition**: if PSRule is noisy with false positives that can't be fixed through Aspire configuration, recommend removing it.
**Affects**: `design-testing.md`.

## S15 — Grafana dashboards as code
**Must prove**: an Azure Monitor dashboard with Grafana (JSON model committed in the repo) is deployed per environment by the AppHost as an Azure resource, with panels over Application Insights custom metrics (e.g. `starter.outbox.pending`).
**Fallback**: Azure Monitor Workbook as code.
**Affects**: `design-observability.md`.

## S16 — Smoke-test job: schedule + manual trigger
**Must prove**: the same Worker image runs as a scheduled job (every 5 minutes) and can be started on demand after deploy (`az containerapp job start` + wait for success) — either one job resource or two job resources from the same project.
**Affects**: `design-environments.md`, `design-observability.md`.

## S17 — `dotnet new` post actions
**Must prove**: (1) "add project to solution" post action with `.slnx` (a templating issue reports it isn't detected — check the current SDK); (2) "add reference" post action targeting existing host projects from an item template run at the repo root; (3) the outer `boring` template can generate an inner, already-substituted `templates/module/.template.config`; (4) TemplateVerifier snapshot tests run in CI.
**Fallback**: printed `dotnet sln add` / `dotnet reference add` instructions.
**Affects**: `design-template.md`.

## S18 — File-based app scripts
**Must prove**: `scripts/*.cs` file-based apps use `#:package` without versions via the repo's `Directory.Packages.props`, while `scripts/Directory.Build.props` isolates them from the solution's analyzer/test settings; shebang execution on Linux/macOS (LF, no BOM); `dotnet build scripts/x.cs` in CI.
**Affects**: `design-template.md`.

## S19 — ARM Private Link for App Configuration (optional)
**Must prove**: with Azure Resource Management Private Link, pass-through auth and private-link delegation, a private-only App Configuration store can be managed (feature flags toggled) via ARM/portal without network line-of-sight.
**If it passes cleanly**: dev App Configuration returns to private-only and dev/prod difference #3 disappears.
**Affects**: `design-environments.md`, `design-configuration.md`.

---

## Result template (`docs/spikes/results/Sxx-name.md`)
```markdown
# Sxx — <name>

- **Date**:
- **Outcome**: pass | partial | fail
- **Versions**: .NET SDK x, Aspire x, packages …

## What was tested
## Evidence
## Surprises / differences from the design docs
## Proposed design changes (needs user approval)
## Cleanup done
```
