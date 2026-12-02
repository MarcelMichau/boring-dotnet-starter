# S02 — Network topology via Aspire

- **Date**: 2026-12-02
- **Outcome**: pass. All eight items work with Aspire 17's built-in APIs. One Aspire bug needed a workaround, and one API gap needed `PublishAsAzureContainerApp`.
- **Versions**: Aspire CLI and hosting 17.0.0 (`Aspire.Hosting.Azure.Network`, `.Sql`, `.KeyVault`, `.AppConfiguration`, `.Redis`, `.ServiceBus`, `.AppContainers`), .NET SDK 11.0.100, `azure/login` v3.1.0 on `ubuntu-latest`.

## What was tested

One [AppHost](../../../spikes/S02-network/AppHost/Program.cs) builds both shapes from `--environment`. The network layout follows the design table: VNet `10.<10|20>.0.0/16` with `aca` /23, `private-endpoints` /24 and `deployment-scripts` /27, each with an NSG. Behind private endpoints are Azure SQL (Basic), Key Vault, App Configuration, Azure Managed Redis and, in prod only, Service Bus. The dev shape keeps App Configuration public (Entra-only) and Service Bus Standard public, and the dev API has an ingress IP allow rule. The prod shape uses an internal environment.

The [API](../../../spikes/S02-network/Api/Program.cs) probes every dependency at startup and on `/probe`. It resolves each host, calls the service with its managed identity, and logs the result. That's how the internal prod shape was checked from outside the VNet.

[Bootstrap.ps1](../../../spikes/S02-network/Bootstrap.ps1) creates one deploy identity per shape. As approved after S03, it derives the RBAC condition from `aspire publish` output and resolves the tenant from the subscription. The [workflow](../../../.github/workflows/spike-02-network.yml) checks before deploying that every role in the published Bicep is covered by the identity's condition. It then runs `aspire deploy` from a GitHub-hosted runner outside the VNet, with one retry, followed by [verify.sh](../../../spikes/S02-network/verify.sh).

## Evidence

Dev: [run 46867438645](https://github.com/MarcelMichau/boring-dotnet-starter/actions/runs/46867438645). Prod: [run 46869092636](https://github.com/MarcelMichau/boring-dotnet-starter/actions/runs/46869092636). Both deploys succeeded on the first attempt: dev in 7m 42s (50 steps), prod in 10m 51s (53 steps).

| Item | Dev | Prod |
| --- | --- | --- |
| 1. VNet, subnets, NSGs | `10.10.0.0/16`; `aca` delegated to `Microsoft.App/environments`; `deployment-scripts` delegated to `Microsoft.ContainerInstance/containerGroups`; an NSG on all three | Same layout on `10.20.0.0/16` |
| 2. Workload-profiles environment | External, Consumption profile, on `aca` | Internal (`vnetConfiguration.internal: true`, static IP `10.20.0.216`). Aspire added a private DNS zone for the environment domain. The API hostname doesn't resolve from public DNS. |
| 3. Private endpoints + DNS zones, public access off | SQL, Key Vault, App Configuration, Redis, plus Aspire's deployment-script file share. Five `privatelink.*` zones. SQL, Key Vault and Redis have `publicNetworkAccess: Disabled`. | Same plus Service Bus; six zones plus the environment zone |
| 4. Service Bus Premium + private endpoint | n/a | Premium, `publicNetworkAccess: Disabled`, `zoneRedundant: true` by default, local auth disabled. Aspire switched the SKU itself when the private endpoint was added. |
| 5. Dev App Configuration and Service Bus | App Configuration: `developer`, private endpoint plus `publicNetworkAccess: Enabled`, `disableLocalAuth: true`. Service Bus: Standard, public, local auth disabled. | App Configuration: `standard`, private only |
| 6. API ingress IP allow rule | `ipSecurityRestrictions` = runner IP `/32`. The runner got 200; this workstation, not on the list, got 403. | n/a (internal) |
| 7. SQL deployment script in the VNet | `Succeeded` in subnet `deployment-scripts` | Same |
| 8. API reaches dependencies privately | SQL `10.10.2.8`, Key Vault `10.10.2.5`, App Configuration `10.10.2.4`, Redis `10.10.2.6`, all with managed identity. Service Bus on its public address, as designed. | SQL `10.20.2.5`, Key Vault `10.20.2.4`, App Configuration `10.20.2.7`, Redis `10.20.2.9`, Service Bus `10.20.2.8` (sent a message) |

The pre-deploy role check passed in both shapes. The AppHost grants five roles, all of which the bootstrap's condition covered: Service Bus Data Owner, Key Vault Secrets User, App Configuration Data Owner, Storage File Data Privileged Contributor (for the SQL deployment script's identity) and AcrPull. Redis access uses access policy assignments, not Azure RBAC.

## Surprises / differences from the design docs

- **Aspire bug: NSG shorthand with `port: "*"`.** Aspire names shorthand rules after the port (`allow-inbound-<port>-<source>`), so `port: "*"` produced `allow-inbound-*-AzureLoadBalancer`. Azure rejected that with `InvalidResourceName`, and the VNet and everything on it failed to deploy. The retry failed the same way, as expected for a deterministic error ([run 46864173794](https://github.com/MarcelMichau/boring-dotnet-starter/actions/runs/46864173794)). Explicit ports fixed it:
  - `aca`: 443 and 80 from Internet.
  - `private-endpoints`: 443, 1433, 10000 and 5671-5672 from VirtualNetwork, then deny Internet.
  - `deployment-scripts`: deny Internet.
  - Azure's default rules already allow AzureLoadBalancer and VNet inbound.
- **The SQL deployment script brings extra resources.** With a private endpoint on SQL, Aspire adds a storage account with a `file` private endpoint and its `privatelink.file.core.windows.net` zone, plus a script identity. That identity needs Storage File Data Privileged Contributor, and the storage account has `allowSharedKeyAccess: true`, which deployment scripts need to mount the share. Public access is disabled. PSRule will likely flag the shared key (S14).
- **No Aspire API for ingress IP rules.** `PublishAsAzureContainerApp` adding `ContainerAppIPSecurityRestrictionRule` works. The spike used one CIDR parameter. A list of IPs, as the design says, needs one rule per entry; that wasn't tested.
- **Aspire's default roles are broader than the design's least privilege.** Without `WithRoleAssignments`, the API gets App Configuration Data **Owner** and Service Bus Data **Owner**. The design asks for Data Reader for the API and Sender/Receiver for the Worker. The bootstrap derives its condition from whatever the AppHost grants, so tightening roles is purely an AppHost change.
- **The Key Vault public-endpoint check proved less than it seemed.** The runner, and later this workstation, got RBAC `Forbidden` because neither has a data role. That isn't the network-level `ForbiddenByConnection`. The lockdown evidence is ARM's `publicNetworkAccess: Disabled` plus the private DNS resolution from inside the VNet. In the prod run, the runner's Key Vault token came back empty (401), but this didn't affect the other checks.
- **Container Apps environments stall during resource group deletion.** Both environments sat in `ScheduledForDelete` for over 20 minutes and held their VNets, even though `WithDashboard(false)` meant no dashboard component this time. A direct `DELETE` on the environment, accepted immediately, is what moved it on, as in S01 and S04. The dashboard component was a coincidence, not the cause.

## Proposed design changes (needs user approval)

**All four approved (2026-12-02)** and applied to `design-environments.md` (NSG rule table, deployment-script storage, the IP allow rule mechanism, the internal environment DNS zone) and `design-template.md` (teardown deletes the environment directly). A list of dev IPs is still unproven: the template build must test one rule per entry.

1. In `design-environments.md`, list the NSG rules explicitly, per subnet and port, instead of "NSGs on every subnet, same rules". Note that Aspire's shorthand can't take `*` as a port.
2. In the network section, add the SQL deployment script's storage account (file private endpoint, `privatelink.file.core.windows.net`, shared-key access required) and its Storage File Data Privileged Contributor role.
3. In the Compute section, implement the dev IP allow rules with `PublishAsAzureContainerApp`, one rule per entry in `Parameters__dev_allowed_ips`. A Bicep loop over a split string still needs proving in the template. The fallback is one Aspire parameter per IP.
4. `teardown.cs` deletes the Container Apps environment directly, and waits for it to go, before deleting the resource group. Resource group deletion alone left the environment, and the VNet with it, in `ScheduledForDelete` in S01, S04 and S02.

## Cleanup done

- Deleted `rg-spike-02` (dev) and `rg-spike-02-prod` (prod). Both environments stalled in `ScheduledForDelete` until a direct environment delete at 11:37 UTC. A subscription query at 11:59 UTC confirmed that no `rg-spike-*` group remains. Service Bus Premium existed for about 10 minutes.
- Removed `AZURE_CLIENT_ID` from the `spike-02-dev` and `spike-02-prod` GitHub environments.
- Registered the `Microsoft.Cache` resource provider on the subscription. It stays registered, at no cost.
