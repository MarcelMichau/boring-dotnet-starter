# 0030. Name Azure resources with Cloud Adoption Framework abbreviations

- **Status:** Accepted
- **Date:** 2026-12-17
- **Related:** [Azure infrastructure](../concepts/azure.md), [ADR 0011](0011-declare-the-network-in-the-apphost.md), [ADR 0013](0013-register-entra-applications-as-bicep.md), [ADR 0023](0023-check-infrastructure-with-psrule.md)

## Context

Aspire names each Azure resource after its Bicep identifier, followed by `uniqueString(resourceGroup().id)`. This gives names such as `api_identity-<13 characters>`, `acaenv<13 characters>` and `private_endpoints_sql_pe-<13 characters>`, which are hard to read in the portal, in cost reports and in alerts. The [Cloud Adoption Framework](https://learn.microsoft.com/en-us/azure/cloud-adoption-framework/ready/azure-best-practices/resource-abbreviations) recommends a resource-type abbreviation as a prefix. Names must still meet each type's [naming rules](https://learn.microsoft.com/en-us/azure/azure-resource-manager/management/resource-name-rules), and some types need names that are unique across Azure.

## Decision

Name every Azure resource `{abbreviation}-{app}-{environment}[-{component}][-{suffix}]`, for example `kv-acme-shop-dev-x7k2`, `id-acme-shop-dev-api` and `nsg-acme-shop-dev-aca`.

- `AzureNames` in the AppHost maps each resource type to its CAF abbreviation. It's registered as an Azure.Provisioning `ResourceNamePropertyResolver` at the front of `AzureProvisioningOptions.ProvisioningBuildOptions.InfrastructureResolvers`, so it names every resource Aspire generates, including those the AppHost never declares (the Container Apps environment's identity and registry, private endpoints, NSGs).
- **Uniqueness.** Types whose names are unique across Azure (Key Vault, Service Bus, SQL server, App Configuration, Storage, Container Registry, Durable Task Scheduler) end with the first four characters of `uniqueString(resourceGroup().id)`. Every redeploy into the same resource group gets the same name. Other types have no suffix.
- **Components.** Types that can occur several times in a resource group (identities, NSGs, private endpoints, public IPs) end with a component taken from the Bicep identifier, such as `api` or `orders-expire-unpaid`. Two resources that would get the same name fail the publish.
- **The app segment** is the template's `--azure-short-name` value, or the solution name when it's left empty. It's cut once, to what fits a Key Vault name (the tightest limit) in the longest environment name, so every resource and both environments share the same app segment. The parameter is a name, like `--name`, not a switch: it adds no combination to test.
- **Length and characters.** Limits and allowed characters come from each resource's `GetResourceNameRequirements()`. Types without hyphens (Storage, Container Registry) join the parts without separators. A name that still can't fit fails the publish.
- **Gaps filled:**
  - Azure.Provisioning's requirements for Container Apps environments leave out hyphens, which the service accepts, so `AzureNames` allows them for that type.
  - Aspire names the SQL admin identity itself, so `Data.cs` sets that name explicitly.
  - The hand-written `workflows.bicep` takes the scheduler's name prefix and suffix length, and the private endpoint's name, as parameters, so the suffix rule lives only in `AzureNames`. The scheduler limits come from its ARM reference (`^[a-zA-Z0-9-]{3,64}$`).
- **Unchanged:**
  - Container app and job names (`api`, `worker`, job names): the API's name feeds the Entra redirect URI ([ADR 0013](0013-register-entra-applications-as-bicep.md)) and in-environment addresses such as `http://api`.
  - Aspire resource names, which drive connection-string keys, module names and `cloud_RoleName`.
  - Child resources (subnets, topics, databases), resource groups (`rg-<app>-<env>`), and alert, action-group and dashboard names.

## Alternatives considered

- **Set `Name` in each resource's `ConfigureInfrastructure` callback.** Misses the resources Aspire creates implicitly, and every new job or module would have to remember to do it.
- **No suffix.** Two solutions with the same name would collide on Key Vault, SQL and other globally unique names.
- **A suffix on every resource.** Adds characters where the resource group already makes the name unique.
- **Short names that rely on the resource group (`id-api`).** Shorter, but harder to find in subscription-wide searches and cost reports.
- **Rename container apps to `ca-`/`caj-`.** Changes the Entra redirect URI and the in-environment addresses for no gain in readability.
- **Shorten the app segment per resource type.** Each type then cuts a long solution name at a different point (`kv-contoso-sup-prod-…` beside `cae-contoso-supplyc-prod`), so the resources of one application no longer share a recognisable name.
- **Derive the short name only from the solution name.** A blind cut can't produce a meaningful abbreviation such as `contoso-sc`.

## Consequences

- The app segment is at most 11 characters with the `dev` and `prod` environments. A longer solution name without `--azure-short-name` is cut: `Contoso.SupplyChain.Platform.Services` gives `kv-contoso-sup-prod-…` and `cae-contoso-sup-prod`. Entra applications and the resource group keep the full solution name.
- A new Azure resource type fails the publish until it has an abbreviation in `AzureNames`.
- Renaming a resource replaces it. Environments deployed with the earlier names must not adopt this convention without a migration (see the changelog).
- As before, a purge-protected Key Vault or App Configuration store reserves its name. Recreating an environment in a resource group with the same name produces the same name, so the deploy fails until the scheduled purge.

## Evidence

On Aspire 17.0.1 and Azure.Provisioning 1.6.0, `aspire publish` for dev and prod named every resource Aspire generates through the resolver at index 0. The exceptions are the SQL admin identity, which Aspire names itself, and the transient SQL deployment script. Outputs consumed by other modules (`NameOutputReference`, `GetOutput("name")`) were unchanged. Solutions generated as `Contoso.SupplyChain.Platform.Services`, with and without `--azure-short-name contoso-sc`, published prod with one app segment on every resource (`kv-contoso-sc-prod-…`, `stcontososcprod…`, `cae-contoso-sc-prod`). The template engine's `coalesce` generator treats the empty default as unset and falls back to the solution name. `AzureNamesTests` in the architecture tests cover the suffixes, the hyphenless types, the single cut of a long app segment, collisions and invalid requests against each type's Azure.Provisioning requirements, without starting the AppHost. With `VERIFY_INFRA=1`, the [template verifier](../contributing.md#verifying-a-change) checks the published dev and prod names with the solution name and with `--azure-short-name`.

A dev environment deployed, upgraded, torn down and redeployed into a resource group of the same name with these names on Azure on 2026-12-30.
