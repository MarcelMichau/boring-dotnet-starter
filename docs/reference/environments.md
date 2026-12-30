# Environment defaults

Compare dev and prod before choosing a deployment target. See [Azure infrastructure](../concepts/azure.md) for the common network topology.

## Remaining dev/prod differences (complete list)

| # | Difference | Reason |
| --- | --- | --- |
| 1 | dev environment external + API IP allowlist; prod internal | Developers need to reach dev (e.g. Scalar) without a corporate network |
| 2 | Service Bus: dev Standard, public endpoint; prod Premium, private endpoint | Private endpoint requires Premium |
| 3 | App Configuration: dev also allows public access (Entra-only auth); prod private only | Toggle dev feature flags from a laptop. Revisit if Azure Resource Management Private Link proves workable (untested; see [Configuration](../concepts/configuration.md)) |
| 4 | Scalar docs client app registration: dev only | API docs UI is off in prod |
| 5 | `appsettings.Dev.json` vs `appsettings.Prod.json` | Per-environment settings, reviewed in PRs |
| 6 | SKUs, replica counts, zone redundancy, retention, audit retention (tables below) | Cost |

Everything else — VNet, subnets, NSGs, private endpoints, private DNS, identities, role assignments, API app registration shape, code paths — is the same.

## One AppHost, one profile object

```text
Starter.AppHost/
  AppHost.cs                 # short: resolve the profile, call the Add* methods
  EnvironmentProfile.cs      # Local | Dev | Prod → all the knobs below, plus the Parameters__* overrides
  appsettings.json           # SharedSettings, Entra pre-authorized clients, ExternalServices
  Infrastructure/
    Networking.cs            # VNet, subnets, NSGs (Azure envs)
    Identity.cs              # Entra app registrations via AddBicepTemplate (Azure envs only)
    Data.cs                  # Azure SQL (+ container locally), private endpoint
    SqlContainerImage.cs     # the pinned Azure SQL Database container image (also linked into the test AppHost)
    DeployJobs.cs            # MigrationService as a manual Container Apps Job, `run-migrations` and `run-smoke-test` pipeline steps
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
| --- | --- | --- |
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
