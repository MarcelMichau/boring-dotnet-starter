# 0011. Declare the network in the AppHost, identical in dev and prod

- **Status:** Accepted
- **Date:** 2026-12-02
- **Related:** [Environments: network](../concepts/azure.md#network-topology-same-in-dev-and-prod), [ADR 0007](0007-model-platform-constraints-in-the-apphost.md), [ADR 0033](0033-make-the-migrations-identity-the-sql-administrator.md) (removes the `deployment-scripts` subnet and its storage account)

## Context

Dev and prod must share one private network topology, so dev catches network problems before prod does. A Container Apps environment's network type and subnet size can't be changed after creation, so the topology has to be right from the first deploy. The deploy runs from a GitHub-hosted runner outside the VNet.

## Decision

- Model the VNet, subnets, NSGs, private endpoints and private DNS zones in the AppHost with `Aspire.Hosting.Azure.Network`:
  - `aca` /23, delegated to `Microsoft.App/environments`;
  - `private-endpoints` /24;
  - `deployment-scripts` /27, delegated to `Microsoft.ContainerInstance/containerGroups`.
- Use a workload-profiles Container Apps environment: external in dev, internal in prod.
- Put SQL, Key Vault and App Configuration behind private endpoints in both environments, with public access off. Service Bus goes behind one in prod only, because a private endpoint forces Premium.
- Dev's App Configuration also keeps Entra-only public access, so operators can toggle flags from a laptop.
- Declare NSG rules with explicit ports. Add dev's ingress IP allow rules through `PublishAsAzureContainerApp`, because Aspire has no API for them.
- Grant every identity explicit least-privilege roles with `WithRoleAssignments`. Aspire's defaults are broader: Data **Owner** on App Configuration and Service Bus.

## Alternatives considered

- **Hand-written Bicep modules** through `AddBicepTemplate` or `ConfigureInfrastructure` for missing pieces. Only needed for the IP rules, which `PublishAsAzureContainerApp` covers.
- **A separate network deployment** from the bootstrap script, with the AppHost referencing existing resources. Not needed.

## Consequences

- Aspire names shorthand NSG rules after the port, so `port: "*"` produces an invalid rule name and the VNet fails to deploy. Ports are always explicit. Azure's default rules already allow AzureLoadBalancer and in-VNet traffic.
- With a private endpoint on SQL, Aspire runs its deployment script inside the VNet. The script brings a storage account with a `file` private endpoint, a `privatelink.file.core.windows.net` zone and a script identity with Storage File Data Privileged Contributor. The account needs `allowSharedKeyAccess: true`, which PSRule suppresses with a justification ([ADR 0023](0023-check-infrastructure-with-psrule.md)).
- An internal environment gets a private DNS zone for its domain, so the API is unreachable from public DNS.
- Resource group deletion leaves the Container Apps environment, and the VNet with it, in `ScheduledForDelete`. `teardown.cs` deletes the environment directly and waits for it.

## Evidence

Spike S02 (2026-12-02), on Aspire 17.0.0. The dev and prod shapes both deployed on the first attempt, in 7m 42s and 10m 51s. A probe API resolved every dependency to a private address from inside the VNet and called it with its managed identity. The dev IP allow rule returned 200 to the runner and 403 elsewhere.

The spike code was in `spikes/S02-network` and `.github/workflows/spike-02-network.yml` up to commit `2129602`.
