# Environments and deployment

Scope: how one AppHost describes local, dev and prod; what differs between dev and prod; how GitHub Actions deploys with `aspire deploy`.

## Key decisions
- **One subscription, one resource group per environment** (`rg-<app>-dev`, `rg-<app>-prod`). Lets the whole thing be tested in a personal subscription.
- **Prod resilience: one region, availability zones on.**
- **Prod deploys need manual approval** (GitHub Environment `prod` with required reviewers).
- **Network topology is identical in dev and prod**: same custom VNet layout, subnets, NSGs and private DNS zones; the Container Apps environment is VNet-integrated (workload profiles) in both.
  - Why: a Container Apps environment's network type and subnet size can't be changed after creation.
- **Private endpoints in both environments for SQL, Key Vault and App Configuration.** Public network access disabled everywhere except: Service Bus in dev (no private endpoint — needs Premium) and App Configuration in dev (private endpoint *plus* public access, Entra-only auth, so feature flags can be toggled from a laptop).
- **Ingress**:
  - **prod**: internal environment — no public endpoint; API reachable only from the VNet and networks connected to it.
  - **dev**: external environment; the API's ingress has **IP allow rules** (developer/office IPs as a parameter). Worker and jobs have no ingress.
  - Permanent difference: the environment's virtual IP type (internal/external) is fixed at creation.
- **Entra app registrations are deployed per environment as Bicep** (Microsoft Graph Bicep extension via `AddBicepTemplate`) — see [API pipeline](api-pipeline.md).
- **Apps run as `Dev` / `Prod`** (`ASPNETCORE_ENVIRONMENT` / `DOTNET_ENVIRONMENT`) — see [Configuration](configuration.md).
- **One-time setup per environment is done by `scripts/bootstrap.cs`** (a .NET file-based app) — see [Template](template.md).

## Remaining dev/prod differences (complete list)
| # | Difference | Reason |
|---|---|---|
| 1 | dev environment external + API IP allowlist; prod internal | Developers need to reach dev (e.g. Scalar) without a corporate network |
| 2 | Service Bus: dev Standard, public endpoint; prod Premium, private endpoint | Private endpoint requires Premium |
| 3 | App Configuration: dev also allows public access (Entra-only auth); prod private only | Toggle dev feature flags from a laptop. Revisit if Azure Resource Management Private Link proves workable (untested; see [Configuration](configuration.md)) |
| 4 | Scalar docs client app registration: dev only | API docs UI is off in prod |
| 5 | `appsettings.Dev.json` vs `appsettings.Prod.json` | Per-environment settings, reviewed in PRs |
| 6 | SKUs, replica counts, zone redundancy, retention, audit retention (tables below) | Cost |

Everything else — VNet, subnets, NSGs, private endpoints, private DNS, identities, role assignments, API app registration shape, code paths — is the same.

## Environment model
| Name | Where | How it starts | AppHost sees | Apps run as |
|---|---|---|---|---|
| Local | Developer machine | `aspire run` | `Development` | `Development` |
| dev | Azure, `rg-<app>-dev` | `aspire deploy --environment dev` | `dev` | `Dev` |
| prod | Azure, `rg-<app>-prod` | `aspire deploy --environment prod` | `prod` | `Prod` |

- We always pass `--environment` explicitly (`aspire deploy` defaults to Production).
- Environment-name checks (`IsDevelopment()` etc.) are banned outside Hosts. Scalar is on in `appsettings.Dev.json`, off in `appsettings.Prod.json`.

## Network topology (same in dev and prod)
| Subnet | dev | prod | Notes |
|---|---|---|---|
| VNet | 10.10.0.0/16 | 10.20.0.0/16 | Non-overlapping, so either can be peered to a hub later |
| `aca` | 10.10.0.0/23 | 10.20.0.0/23 | Delegated to `Microsoft.App/environments`; workload profiles (Consumption profile); can't be resized later |
| `private-endpoints` | 10.10.2.0/24 | 10.20.2.0/24 | SQL, Key Vault, App Configuration (+ Service Bus in prod), and the SQL deployment script's storage account (`file`) |
| `deployment-scripts` | 10.10.3.0/27 | 10.20.3.0/27 | Aspire's in-VNet deployment script for SQL with a private endpoint — exercised in dev too. Delegated to `Microsoft.ContainerInstance/containerGroups` by `WithAdminDeploymentScriptSubnet` |
| reserved | 10.10.4.0/22 | 10.20.4.0/22 | Future: gateway, jump host, Application Gateway |

- NSGs on every subnet, same rules in both environments, declared with Aspire's shorthand (`AllowInbound`/`DenyInbound`). Ports are always explicit, because Aspire names each rule after its port and `*` produces a rule name Azure rejects ([ADR 0011](../adr/0011-declare-the-network-in-the-apphost.md)). Azure's default rules already allow AzureLoadBalancer and in-VNet traffic.

  | Subnet | Inbound rules |
  |---|---|
  | `aca` | Allow 443 and 80 from Internet (dev, external); from VirtualNetwork in prod |
  | `private-endpoints` | Allow 443 (Key Vault, App Configuration, Service Bus), 1433 (SQL), 5671-5672 (Service Bus AMQP) from VirtualNetwork; deny Internet |
  | `deployment-scripts` | Deny Internet |

  Every subnet also denies outbound SSH (22) and RDP (3389) to the VirtualNetwork, and the `private-endpoints` subnet has default outbound access turned off.
- **SQL deployment script extras**: with a private endpoint on SQL, Aspire adds a storage account for the script's file share. It has its own `file` private endpoint and `privatelink.file.core.windows.net` zone, a script identity with Storage File Data Privileged Contributor, and `allowSharedKeyAccess: true`, which deployment scripts require. Public access stays disabled ([ADR 0011](../adr/0011-declare-the-network-in-the-apphost.md)).
- Private DNS zones for each private-endpoint service, linked to the VNet, in both environments (plus Service Bus in prod). The internal prod environment also gets a private zone for its default domain (`WithInternalLoadBalancer`).
- No NAT gateway by default; a parameter turns one on for a static egress IP.
- Still public (managed identity, no keys) in both environments: container registry (GitHub-hosted runners push to it), Application Insights/Log Analytics ingestion.
- Durable Task Scheduler: a private endpoint (group `scheduler`, zone `privatelink.durabletask.io`) with public network access disabled, in dev and prod. It works on the Consumption SKU ([ADR 0022](../adr/0022-run-workflows-on-durable-task-scheduler.md)).
- Connecting a corporate network (hub peering, VPN, ExpressRoute, DNS forwarding) is the landing zone's job. The template outputs VNet IDs and address spaces.

## Cost notes on dev private endpoints
- Each private endpoint is billed per hour plus per GB processed, and each private DNS zone has a small monthly charge.
- App Configuration: the Free tier has no Private Link; dev uses the **Developer** tier (supports 1 private endpoint). Prod uses Standard.
- SQL (serverless) and Key Vault (Standard) support private endpoints without a tier change.
- Side effect: nobody can connect to dev SQL/Key Vault from a laptop — same as prod.

## One AppHost, one profile object
```
Starter.AppHost/
  AppHost.cs                 # short: resolve the profile, call the Add* methods
  EnvironmentProfile.cs      # Local | Dev | Prod → all the knobs below, plus the Parameters__* overrides
  appsettings.json           # SharedSettings, Entra pre-authorized clients, ExternalServices
  Infrastructure/
    Networking.cs            # VNet, subnets, NSGs (Azure envs)
    Identity.cs              # Entra app registrations via AddBicepTemplate (Azure envs only)
    Data.cs                  # Azure SQL (+ container locally), private endpoint
    SqlContainerImage.cs     # the pinned Azure SQL Database container image (also linked into the test AppHost)
    Migrations.cs            # MigrationService as a manual Container Apps Job + `run-migrations` pipeline step
    Messaging.cs             # Service Bus namespace (private endpoint only if profile.ServiceBusPrivate), topology
    Configuration.cs         # App Configuration (public access per profile), Key Vault, private endpoints
    ExternalReferences.cs    # declared external HTTP services: Aspire resources, Key Vault grants
    Workflows.cs             # Durable Task Scheduler (only with --workflows): Aspire's emulator locally; in Azure a Bicep
                             # template (scheduler, task hub, role, private endpoint), because Aspire's DTS integration doesn't publish ([ADR 0022](../adr/0022-run-workflows-on-durable-task-scheduler.md))
    Observability.cs         # Log Analytics, Application Insights; AddMonitoring: alerts, action group, dashboard
    AuditLogs.cs             # resource audit diagnostic settings
    Compute.cs               # ACA environment (internal/external per profile), api (+ IP rules), worker, smoke test,
                             # scale rules, identities, ASPNETCORE_ENVIRONMENT per profile
    Jobs.cs                  # one Container Apps Job per declared job, with its identity and roles
    Bicep/                   # entra, entra-preauth, monitoring, dashboard, workflows (single files)
    Dashboards/              # Grafana JSON models
```

```csharp
// AppHost.cs (template conditionals for --workflows left out)
var builder = DistributedApplication.CreateBuilder(args);
var profile = EnvironmentProfile.From(builder.Environment, builder.Configuration);

var network = builder.AddNetworking(profile);                    // VNet in dev and prod; none locally
var telemetry = builder.AddObservability(profile);
var containerApps = builder.AddContainerAppsEnvironment(profile, network, telemetry);
var entra = builder.AddIdentity(profile, containerApps);         // app registrations in dev and prod; none locally (user-jwts)
var database = builder.AddData(profile, network);
var serviceBus = builder.AddMessaging(profile, network, ModuleCatalog.Messaging);
var configuration = builder.AddConfiguration(profile, network);
var workflows = builder.AddWorkflows(profile, network);

builder.AddCompute(profile, new AppDependencies(database, serviceBus, configuration, telemetry, entra) { Workflows = workflows });

if (configuration is { AppConfiguration: { } appConfiguration, KeyVault: { } keyVault })   // Azure only
{
    builder.AddMonitoring(profile, telemetry, new MonitoredResources(/* the resources the alerts watch */));
}

builder.Build().Run();
```

## What differs in sizing
Defaults come from `EnvironmentProfile`. The values marked *(parameter)* can be overridden per environment with a `Parameters__*` GitHub Environment variable (`Parameters__sql_vcores`, `api_max_replicas`, `worker_max_replicas`, `log_retention_days`, `messages_per_replica`, `dts_capacity_units`, `ingestion_alert_mb`, `nat_gateway`); the rest change in code.
| Concern | dev (cost-optimised) | prod |
|---|---|---|
| Azure SQL | General Purpose serverless, auto-pause after 1h | General Purpose provisioned, 2 vCores *(parameter)*, zone-redundant |
| Service Bus | Standard, public endpoint | Premium, 1 messaging unit, private endpoint, zone-redundant (Premium's default in a region with zones; nothing to set, [ADR 0020](../adr/0020-zone-redundancy-in-prod.md)) |
| App Configuration | Developer, private endpoint + public (Entra-only) | Standard, private only, purge protection on |
| Key Vault | Standard | Standard, purge protection on |
| Durable Task Scheduler | Consumption | Consumption by default; Dedicated with `Parameters__dts_capacity_units` (1–3) *(parameter, both environments)*. Zone redundancy (3 CUs) depends on the region: `southafricanorth` reported none ([ADR 0020](../adr/0020-zone-redundancy-in-prod.md)) |
| ACA environment | External, no zone redundancy | Internal, zone redundancy on |
| API ingress | External + IP allow rules (`Parameters__dev_allowed_ips`, one `ipSecurityRestrictions` rule per entry, added with `PublishAsAzureContainerApp` because Aspire has no ingress IP API) | Environment-internal VIP |
| API replicas | min 0, max 2 *(parameter)* | min 2, max 10 *(parameter)* |
| Worker replicas | min 1 (outbox relay), max 2 *(parameter)* | min 2, max 10 *(parameter)* |
| Worker scaling | KEDA rule per subscription, 10 messages per replica *(parameter)* | Same |
| Log Analytics retention | 30 days *(parameter)* | 90 days *(parameter)* |
| Log Analytics daily cap | 1 GB | None (alert 9 instead) |
| Ingestion alert threshold | 800 MB/day *(parameter)* | 5000 MB/day *(parameter)* |
| Audit retention | 90 days | 7 years |
| Alerts | Email (`Parameters__alert_emails`) | Email + webhook (`Parameters__alert_webhook`) |

## Identity & access
- One **user-assigned managed identity per compute resource** (api, worker, each job), created by the AppHost.
- Explicit least-privilege role assignments (`WithRoleAssignments`): API gets SQL + App Configuration Data Reader + Monitoring Metrics Publisher; Worker additionally gets Service Bus Data Sender/Receiver and **Durable Task Data Contributor** on its task hub (it starts and runs orchestrations; the *Durable Task Worker* role can't schedule them, [ADR 0022](../adr/0022-run-workflows-on-durable-task-scheduler.md)); Every job identity gets Monitoring Metrics Publisher. Declared jobs (all but `smoke-test`) also get App Configuration Data Reader, plus Service Bus Data Sender/Receiver or a database role only when their `JobAccess` asks (`dlq-replay`: Service Bus, no database). `smoke-test` gets nothing else: it calls the API over HTTP. Service Bus roles are assigned on the namespace. The API has no Service Bus role. API, Worker and individual module jobs receive Key Vault Secrets User only when a declared external service needs it. The migration job has no App Configuration access.
- People who toggle flags or change runtime settings get **App Configuration Data Owner** on the store (dev: the team; prod: a small ops group). Access keys are disabled on both stores.
- SQL: Entra authentication only (SQL auth disabled); audit tables insert-only for app identities (see [Audit](audit.md)).
- Container registry: admin user off, pulls via managed identity.
- **Container images**: built by the .NET SDK's container publishing under `aspire deploy`, with no Dockerfiles. Hosts set `ContainerFamily` to `resolute-chiseled-extra` for the .NET 11 images on Ubuntu 26.04. Chiseled images omit the shell and package manager. The `-extra` variant keeps ICU and time zone data for SqlClient and `TimeProvider`/`DateTimeOffset` work. Images run as the SDK's default non-root `app` user. Aspire's container build honours the property, and the apps, jobs and probes work on the chiseled image. [Microsoft's .NET 11 ASP.NET image tags](https://github.com/dotnet/dotnet-docker/blob/main/README.aspnet.md#full-tag-listing)
- **Deploying identity** — a **user-assigned managed identity per environment**, created by `scripts/bootstrap.cs`, with a GitHub OIDC **federated credential** that matches the repository's exact environment subject:
  - New GitHub.com repositories use `repo:<owner>@<owner-id>/<repo>@<repo-id>:environment:<env>`. Older repositories can still use the name-only subject, and repositories can customize their claims. Resolve or accept the exact subject before creating the credential. [GitHub OIDC reference](https://docs.github.com/en/actions/reference/security/oidc#immutable-subject-claims)
  - Azure RBAC on its own resource group only: **Contributor** + **Role Based Access Control Administrator**, conditioned to assigning only the roles the AppHost grants (not unconstrained User Access Administrator). The role list comes from `aspire publish` output; the deploy workflow fails early, naming the missing role, when the AppHost grants a role outside the condition.
  - Microsoft Graph: `Application.ReadWrite.OwnedBy` app role (admin consent once per tenant).
  - No app registration and no secret for the deployer itself.

## CI/CD (GitHub Actions)
```
ci.yml       (pull_request, push to main)
  see [Testing](testing.md): fast tests (incl. building scripts), integration, system, infra (aspire publish + PSRule)

codeql.yml   (pull_request, push to main, weekly)

deploy.yml   (push to main, manual) → deploy-environment.yml, once per environment
  deploy-dev  ── GitHub Environment "dev"
     azure/login (OIDC → dev deploy identity)
     aspire deploy --environment dev --non-interactive   (one retry after a short wait on failure)
     smoke test (Container Apps Job)
  deploy-prod ── GitHub Environment "prod", required reviewers (manual approval)
     same steps with --environment prod
```
- **No Azure secrets in GitHub**: OIDC workload identity federation; `AZURE_CLIENT_ID` / `AZURE_TENANT_ID` are plain variables set by the bootstrap script.
- **All deploy inputs come from GitHub Environment variables**: `Azure__SubscriptionId`, `Azure__Location`, `Azure__ResourceGroup`, `Azure__TenantId`, `Parameters__*`. The deploy workflow passes every `Parameters__*` variable the environment has (and only those it has, so an unset one keeps the AppHost's default rather than becoming an empty string). The `Parameters__snake_case` settings are plain configuration that `EnvironmentProfile` reads (GitHub variable names allow only letters, digits and underscores). A new Aspire parameter (`AddParameter`) needs a name of letters, digits and hyphens; read a `Parameters:snake_case` setting into it with `AddParameterFromConfiguration("kebab-name", "Parameters:snake_case")`, as `dev-allowed-ips` does.
- **One retry of `aspire deploy`**: Entra's replication lag can fail the first creation of an app registration's service principal. Every resource is idempotent, so the job waits briefly and runs `aspire deploy` once more before failing ([ADR 0013](../adr/0013-register-entra-applications-as-bicep.md)).
- **Deployment state cache is NOT used in CI** (it stores prompted values, possibly secrets, in plain text). Never pass `--clear-cache` in CI (known issue: it cancels in non-interactive mode).
- **Rebuild per environment from the same commit**; reproducibility from `global.json`, Central Package Management and NuGet lock files.
- **Smoke test runs inside the environment** after each deploy (and every 5 minutes): `/health/ready` + protected endpoint returns 401 without a token. GitHub-hosted runners can't reach the internal prod API.
  - One scheduled `smoke-test` job ([ADR 0025](../adr/0025-run-smoke-tests-as-one-scheduled-job.md)): the deploy workflow starts it with `az containerapp job start` and waits for the execution's result.
  - It calls the API at `http://<api>`, the in-environment app name, set by the AppHost in Azure. Dev's ingress IP allow list blocks the environment FQDN even from inside the environment; app-name calls skip it, so the allow list stays exactly the developers' addresses.
  - The protected path is the Worker setting `Smoke:ProtectedPath` (one of a module's GET endpoints). With no module there is no protected endpoint, and the 401 check is skipped with a warning.
  - Cost: every 5 minutes keeps one dev API replica warm, though dev's API minimum is 0.

## Database migrations in Azure
- Migrations must be backward compatible (expand → deploy → contract).
- The MigrationService runs as a manual-trigger Container Apps Job and must finish before new API/Worker revisions go live ([ADR 0014](../adr/0014-run-migrations-as-a-job-before-rollout.md)):
  - `aspire deploy` deploys a manual job but never runs it, and `WaitForCompletion` only orders local `aspire run`. The AppHost keeps `WaitForCompletion(migrations)` for local runs.
  - A custom pipeline step, `run-migrations` (`builder.Pipeline.AddStep`), depends on `provision-<migrations>-containerapp` and is required by every `provision-<api|worker>-containerapp`. It starts a job execution through ARM (`Azure.ResourceManager.AppContainers`), polls it, and throws unless it ends `Succeeded`. The deploy, and with it the rollout, stops, and the previous revisions keep serving.
  - The job sets `ReplicaRetryLimit = 0`, so a bad migration isn't retried blindly, and an explicit `ReplicaTimeout`.
  - The step uses the same credential source Aspire uses for provisioning, so CI and a local `aspire deploy` behave the same.
  - A failed deploy still updates the job definition to the new image. The next successful deploy overwrites it, and the job is manual, so nothing runs it by accident.
  - `aspire deploy --list-steps` reports the step's dependency as unknown, because per-resource compute steps only exist once a deploy starts. A real deploy resolves it.


## Related decisions

- [ADR 0003: Separate Azure provisioning from runtime access](../adr/0003-separate-azure-provisioning-from-runtime-access.md)
- [ADR 0007: Model platform constraints in the AppHost](../adr/0007-model-platform-constraints-in-the-apphost.md)
- [ADR 0010: Deploy from CI with `aspire deploy` and no cached state](../adr/0010-deploy-from-ci-without-cached-state.md)
- [ADR 0011: Declare the network in the AppHost, identical in dev and prod](../adr/0011-declare-the-network-in-the-apphost.md)
- [ADR 0012: Deploy as a managed identity with OIDC and conditioned RBAC](../adr/0012-deploy-as-a-managed-identity-with-oidc.md)
- [ADR 0014: Run migrations as a job from a deploy pipeline step](../adr/0014-run-migrations-as-a-job-before-rollout.md)
- [ADR 0019: Scale the Worker with KEDA Service Bus rules and managed identity](../adr/0019-scale-the-worker-with-keda-and-managed-identity.md)
- [ADR 0020: Zone redundancy in prod, and Durable Task Scheduler on Consumption](../adr/0020-zone-redundancy-in-prod.md)
- [ADR 0022: Run long workflows on a private Durable Task Scheduler](../adr/0022-run-workflows-on-durable-task-scheduler.md)
- [ADR 0025: Run smoke tests as one scheduled job inside the environment](../adr/0025-run-smoke-tests-as-one-scheduled-job.md)
