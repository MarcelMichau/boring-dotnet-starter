# Azure infrastructure

The AppHost describes two Azure environments. Both use the same network layout. Ingress, service tiers and availability settings vary by environment.

Compare [environment defaults](../reference/environments.md) or inspect the [deployment pipeline](../reference/deployment.md).

```mermaid Container Apps runs the API, Worker and jobs in a virtual network. SQL and Service Bus support the application.
flowchart TD
    A[Container Apps environment] --> B[API]
    A --> C[Worker and jobs]
    B --> D[Azure SQL]
    C --> D
    C --> E[Azure Service Bus]
```

## Key decisions

- **One subscription, one resource group per environment** (`rg-<app>-dev`, `rg-<app>-prod`). Lets the whole thing be tested in a personal subscription.
- **Resource names use [Cloud Adoption Framework abbreviations](https://learn.microsoft.com/en-us/azure/cloud-adoption-framework/ready/azure-best-practices/resource-abbreviations)**: `{abbreviation}-{app}-{env}[-{component}]`, such as `id-acme-shop-dev-api` and `log-acme-shop-dev`. Globally unique types end with a four-character suffix from the resource group, such as `kv-acme-shop-dev-x7k2`. Storage and Container Registry names have no hyphens. The app part is the `--azure-short-name` template value or the solution name, cut to at most 11 characters so every resource shares it. Container app and job names stay as the Aspire resource names (`api`, `worker`) ([ADR 0030](../adr/0030-name-azure-resources-with-caf-abbreviations.md)).
- **Prod resilience: one region, availability zones on.**
- **Prod deploys need manual approval** (GitHub Environment `prod` with required reviewers).
- **Network topology is identical in dev and prod**: same custom VNet layout, subnets, NSGs and private DNS zones; the Container Apps environment is VNet-integrated (workload profiles) in both.
  - Why: a Container Apps environment's network type and subnet size can't be changed after creation.
- **Private endpoints in both environments for SQL, Key Vault and App Configuration.** Public network access disabled everywhere except: Service Bus in dev (no private endpoint — needs Premium) and App Configuration in dev (private endpoint *plus* public access, Entra-only auth, so feature flags can be toggled from a laptop).
- **Ingress**:
  - **prod**: internal environment — no public endpoint; API reachable only from the VNet and networks connected to it.
  - **dev**: external environment; the API's ingress has **IP allow rules** (developer/office IPs as a parameter). Worker and jobs have no ingress.
  - Permanent difference: the environment's virtual IP type (internal/external) is fixed at creation.
- **Entra app registrations are deployed per environment as Bicep** (Microsoft Graph Bicep extension via `AddBicepTemplate`) — see [API pipeline](../reference/entra.md).
- **Apps run as `Dev` / `Prod`** (`ASPNETCORE_ENVIRONMENT` / `DOTNET_ENVIRONMENT`) — see [Configuration](configuration.md).
- **One-time setup per environment is done by `scripts/bootstrap.cs`** (a .NET file-based app) — see [Template](../reference/scripts.md).

## Environment model

| Name | Where | How it starts | AppHost sees | Apps run as |
| --- | --- | --- | --- | --- |
| Local | Developer machine | `aspire run` | `Development` | `Development` |
| dev | Azure, `rg-<app>-dev` | `aspire deploy --environment dev` | `dev` | `Dev` |
| prod | Azure, `rg-<app>-prod` | `aspire deploy --environment prod` | `prod` | `Prod` |

- We always pass `--environment` explicitly (`aspire deploy` defaults to Production).
- Environment-name checks (`IsDevelopment()` etc.) are banned outside Hosts. Scalar is on in `appsettings.Dev.json`, off in `appsettings.Prod.json`.

## Network topology (same in dev and prod)

| Subnet | dev | prod | Notes |
| --- | --- | --- | --- |
| VNet | 10.10.0.0/16 | 10.20.0.0/16 | Non-overlapping, so either can be peered to a hub later |
| `aca` | 10.10.0.0/23 | 10.20.0.0/23 | Delegated to `Microsoft.App/environments`; workload profiles (Consumption profile); can't be resized later |
| `private-endpoints` | 10.10.2.0/24 | 10.20.2.0/24 | SQL, Key Vault, App Configuration (+ Service Bus in prod), and the SQL deployment script's storage account (`file`) |
| `deployment-scripts` | 10.10.3.0/27 | 10.20.3.0/27 | Aspire's in-VNet deployment script for SQL with a private endpoint — exercised in dev too. Delegated to `Microsoft.ContainerInstance/containerGroups` by `WithAdminDeploymentScriptSubnet` |
| reserved | 10.10.4.0/22 | 10.20.4.0/22 | Future: gateway, jump host, Application Gateway |

- NSGs on every subnet, same rules in both environments, declared with Aspire's shorthand (`AllowInbound`/`DenyInbound`). Ports are always explicit, because Aspire names each rule after its port and `*` produces a rule name Azure rejects ([ADR 0011](../adr/0011-declare-the-network-in-the-apphost.md)). Azure's default rules already allow AzureLoadBalancer and in-VNet traffic.

  | Subnet | Inbound rules |
  | --- | --- |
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
