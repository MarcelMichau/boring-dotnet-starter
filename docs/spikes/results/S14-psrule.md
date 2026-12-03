# S14 — PSRule for Azure over `aspire publish` output

- **Date**: 2026-12-03
- **Outcome**: pass. The output analyses cleanly for dev and prod, and the noise is manageable: every finding was either fixed in the AppHost or suppressed with a justification. Two gaps needed small workarounds (below), and the analysis runs from a script, not the `microsoft/ps-rule` action.
- **Versions**: .NET SDK 11.0.100, Aspire 17.0.0, PSRule 2.9.0, PSRule.Rules.Azure 1.47.0 (PSRule 3 is still prerelease), Bicep 0.46.1

## What was tested

- `aspire publish --environment dev|prod` of the template's AppHost. The output has three parts:
  - a subscription-scope `main.bicep` with three parameters (`resourceGroupName`, `location`, `principalId`);
  - one module per resource, referenced from `main.bicep`;
  - one module per compute resource (api, worker, migrations), which `main.bicep` doesn't reference. Aspire deploys those on their own with values from main's outputs.
- PSRule's Bicep expansion through a `.bicepparam` file, and through ARM JSON with a parameter file.
- The `Azure.Default` baseline, the fixes and suppressions, the SARIF output, and a negative check.

## Evidence

- **`.bicepparam` expansion** (`AZURE_BICEP_PARAMS_FILE_EXPANSION`) expanded `main.bicepparam` to 6 objects, none matched by a rule. Compiling to ARM JSON with `bicep build` and expanding with `Export-AzRuleTemplateData` and a parameter file gave 79 dev resources across every expected type.
- **Compute modules.** They need values for about 15–20 parameters without defaults. Their names come from Aspire (`aca_env_outputs_azure_container_apps_environment_id`, `api_containerport`). A generator gives each parameter a placeholder of its declared type. Three name patterns need specific values:
  - `*_id`: a resource ID;
  - `*port`: a number, because the template applies `int()` to it;
  - `*allowed_ips`: a CIDR, because the template splits it.

  An expansion error fails the run, so a new parameter shape is noticed.
- **Graph extension resources** (the Entra templates) drop out of expansion silently: the `entra` deployments remain, with no `Microsoft.Graph/*` objects and no errors. No exclusion is needed.
- **First run, before any change**: 35 failures in dev and 34 in prod across 25 rules. Roughly:
  - real hardening gaps;
  - documented dev/prod differences;
  - monitoring work already planned for phase 6;
  - cost choices;
  - tags.
- **Fixed in the AppHost (no design change):**
  - Service Bus minimum TLS 1.2;
  - Key Vault `networkAcls.defaultAction: Deny` with no bypass, and soft delete stated explicitly;
  - outbound deny rules for SSH (22) and RDP (3389) to `VirtualNetwork` on every subnet's NSG;
  - `defaultOutboundAccess: false` on the private-endpoint subnet;
  - no anonymous blob access on Aspire's SQL deployment-script storage account;
  - purge protection on prod's App Configuration store (a proposal, below).
- **False positive, worked around.** `Azure.NSG.LateralTraversal` reads only inline `properties.securityRules`. Aspire emits each rule as a child `securityRules` resource, which expansion nests under the NSG's `resources`. The script copies the child rules into `properties.securityRules` before analysis. With the deny rules removed from the published Bicep, the rule fails again (negative check).
- **Environment scoping.** Suppressions are `SuppressionGroup` resources in `.ps-rule/`. The script names the resource group `psrule-<env>`, so `id` contains the environment, and a group can select on `field: id, contains: /resourceGroups/psrule-dev`.
- **PSRule 2.9 null reference.** A `SuppressionGroup` without an `if` condition fails the whole run with `Object reference not set to an instance of an object`. Groups that apply everywhere use `if: { field: type, exists: true }`.
- **Result after the fixes and suppressions**: dev 469 rules over 85 resources, prod 493 rules over 90 resources, 0 failed, 0 errored. SARIF written (PSRule driver). `ruleSuppressed: Warn` printed 1,613 warnings, one per suppressed rule and resource, so it is `Ignore`. The suppression file is the reviewed list.
- **Run time**: about 15 seconds per environment after `aspire publish`.

### Suppressions (`.ps-rule/Starter.Suppressions.Rule.yaml`)

| Group | Rules | Scope | Justification |
|---|---|---|---|
| Tags | `Azure.Resource.UseTags` | all | One resource group per environment is the cost and ownership boundary; Aspire tags with `aspire-resource-name` |
| SingleRegion | `ACR.GeoReplica`, `AppConfig.GeoReplica`, `Log.Replication` | all | One region (design) |
| Registry | `ACR.MinSku`, `ACR.ExportPolicy` | all | Basic registry, pulled by managed identity; export policies need Premium |
| SqlDefender | `SQL.DefenderCloud`, `SQL.VAScan`, `SQL.MaintenanceWindow` | all | Defender for SQL is a paid, subscription-level plan; default maintenance window |
| SqlDeploymentScriptStorage | `Storage.LocalAuth`, `Storage.SoftDelete`, `Storage.ContainerSoftDelete` | `sql-store` only | Aspire's deployment-script share is mounted with the account key; transient files only |
| Phase6.Monitoring | `AppInsights.LocalAuth`, `AppConfig.AuditLogs`, `KeyVault.Logs`, `ServiceBus.AuditLogs`, `SQL.Auditing` | all, temporary | Entra-only ingestion and diagnostic settings land in phase 6 (S12) |
| Dev | `ContainerApp.PublicAccess`, `ContainerApp.AvailabilityZone`, `ContainerApp.MinReplicas`, `AppConfig.SKU`, `KeyVault.PurgeProtect` | dev | Documented dev differences #1 and #6 |
| Prod.InternalIngress | `ContainerApp.RestrictIngress` | prod | Internal environment: only the VNet reaches the API |

## Surprises / differences from the design docs

- The design names the `microsoft/ps-rule` action with Bicep file expansion. Expanding `.bicepparam` loses most of `main.bicep`'s resources, and the compute modules need generated parameters, so CI runs `.ps-rule/analyse.ps1` with the PowerShell modules instead. The result is the same: `Azure.Default`, blocking, SARIF to code scanning.
- The design puts suppressions in `ps-rule.yaml`. PSRule's option file can only suppress by target name, and Aspire's names carry a hash. Environment-scoped suppressions need `SuppressionGroup` resources, which live in `.ps-rule/`. `ps-rule.yaml` keeps the configuration.
- Code scanning (the SARIF upload) needs a public repository or GitHub Code Security. The upload step continues on error, so the PSRule steps remain the gate.

## Proposed design changes (approved 2026-12-03, applied)

1. `design-testing.md`, layer 7: run PSRule from `.ps-rule/analyse.ps1` (ARM JSON expansion with generated placeholder parameters, NSG child rules folded in), not the `microsoft/ps-rule` action. Keep suppressions as `SuppressionGroup`s in `.ps-rule/`, scoped by environment through the `psrule-<env>` resource group. Gap filled: the NSG child-rule folding.
2. `design-environments.md`, sizing table: purge protection on prod's App Configuration store, matching prod's Key Vault. It protects flags and runtime settings from purging. Like Key Vault's, a torn-down prod store's name can't be reused until its soft-delete retention ends.
3. Review condition: PSRule stays. Every finding was actionable or a documented difference, and nothing needed a suppression for a false positive that the AppHost couldn't fix, except the NSG case, which has a workaround.

## Cleanup done

Local only: the publish output and expansions in the scratchpad. No Azure resources.
