# Phase 8 Stage 1 · Azure verification runbook

Stage 1 uses local builds and read-only Azure queries. The deployment sequence below is for a separately approved Stage 2. Candidate region `southafricanorth`. Use one disposable generated repository and dedicated `rg-acme-shop-dev` and `rg-acme-shop-prod` groups. Never reuse these names if they already belong to another run.

## Reproduce the local evidence

Read the [phase 5](phase-5-ci-cd.md), [phase 6](phase-6-azure-features.md), [phase 7](phase-7-module-template-and-ci.md) and [phase 7b](phase-7b-simplifications.md) notes. From the starter checkout, use a Linux shell with .NET 11.0.100, Docker with Linux containers, PowerShell, Azure CLI with Bicep, PSRule.Rules.Azure 1.47.0, and actionlint 1.7.12. Use a new disk-backed directory outside the checkout. The matrix replaces its work directory and installs/uninstalls the local package in the current .NET template hive. Run in a disposable user or machine when that hive is in use.

```bash
evidence=$(mktemp -d "$HOME/phase8.XXXXXXXX")
set -o pipefail
VERIFY_INFRA=1 bash eng/verify-template.sh "$evidence/matrix" 2>&1 | tee "$evidence/matrix.log"
pkg=$(find "$evidence/matrix/pkg" -name '*.nupkg' -print -quit)
sha256sum "$pkg" > "$evidence/package.sha256"
dotnet new install "$pkg" --debug:custom-hive "$evidence/hive"
dotnet new boring -n Acme.Shop -o "$evidence/Acme.Shop" \
  --sample-module true --workflows true --ci github --debug:custom-hive "$evidence/hive"
cd "$evidence/Acme.Shop"
bash .config/restore-tools.sh
dotnet build -warnaserror
dotnet test --no-build
actionlint
for env in dev prod; do
  Azure__Location=southafricanorth dotnet aspire publish --environment "$env" \
    --output-path "$evidence/baseline-$env" --non-interactive
  pwsh -NoProfile -File .ps-rule/analyse.ps1 -Environment "$env" \
    -PublishPath "$evidence/baseline-$env" -SarifPath "$evidence/psrule-$env.sarif"
done
```

PSRule expands placeholder parameters, including its configured `swedencentral` location. Its results cover published resource shape and policy. Use the subscription checks below for candidate-region evidence.

The Stage 1 source was `471e07f94922cd04ad26f8782b06781d7a1d0424`. The package was `Boring.Templates.0.1.0-verify.1796709171.nupkg`. The generated baseline built with zero warnings and passed 177 tests. Dev and prod publishes passed. PSRule processed 626 rules over 122 resources in dev and 655 over 130 in prod with zero failures and errors. Actionlint passed. The candidate-region bootstrap dry run and both teardown dry runs passed using fixture IDs.

The five template snapshots passed from a clean Git archive of that source. Running against the workstation checkout surfaced ignored IDE and restore files in the snapshot comparison. The archive reproduced CI's clean input without deleting workstation files or changing snapshots. To reproduce from `template/tests` in a clean checkout, run `dotnet restore Boring.Templates.Tests --locked-mode` followed by `dotnet test --project Boring.Templates.Tests --no-restore`.

The generated Billing branch passed 192 tests after accepting the additional OpenAPI paths. Its locked restore passed. Both publishes include the new permission, topic and quarter-hour schema-check job. PSRule passed 653 rules over 127 resources in dev and 682 over 135 in prod. The settings and revert publishes verified `1.0 → 0.5 → 1.0` on all nine compute templates. From the unpacked evidence archive, `git clone local/generated-phases.bundle Acme.Shop` restores the generated baseline and the `phase8-billing` and `phase8-settings` branches. Review the commits or the matching patches in `local/` before selecting a scratch remote for Stage 2.

The full `VERIFY_INFRA=1 bash eng/verify-template.sh` run exited 0. All eight variants built with warnings as errors, passed 1,159 tests in aggregate, built the scripts and passed their dry runs. Both module variants also rejected a deliberately omitted catalog registration.

| Case | Tests passed | Dev and prod publish | PSRule dev / prod | actionlint |
| --- | ---: | --- | --- | --- |
| default | 177 | Passed | Passed, 122 / 130 resources | Passed |
| no-sample | 81 | Passed | Passed, 117 / 125 resources | Passed |
| no-workflows | 173 | Passed | Passed, 118 / 126 resources | Passed |
| no-ci | 177 | Passed | CI disabled | CI disabled |
| minimal | 81 | Passed | CI disabled | CI disabled |
| skip-restore | 177 | Passed | Passed, 122 / 130 resources | Passed |
| modules | 104 | Passed | Passed, 117 / 125 resources | Passed |
| orders-modules | 189 | Passed | Passed, 118 / 126 resources | Passed |

## Read-only preflight

Confirm the selected subscription and tenant privately with the operator before proceeding. Read the caller's effective ARM permissions and confirm a tenant admin for the deploy identity's Microsoft Graph `Application.ReadWrite.OwnedBy` consent. Check the exact GitHub environment OIDC subject, required reviewer support for the repository plan and visibility, a dev egress CIDR, and an approved VNet-connected client for any authenticated prod API probes. The in-environment smoke job is the default prod HTTP probe. Reserve a scratch name or verify both computed groups and both environments are unused. Review the actual variables consumed by `deploy-environment.yml`. Its current workflow forwards `Parameters__dev_allowed_ips`; options such as alert emails and the prod webhook require explicit forwarding if notification delivery is in scope. Leave the DTS capacity override and NAT off. Keep the zone-redundant prod shape subject to explicit approval for the paid SKUs.

GitHub Free, Pro and Team restrict required reviewers to public repositories. If the chosen scratch repository cannot enforce the reviewer gate, hold the live run pending an approved repository or another explicit prod approval mechanism. Resolve the exact OIDC subject from the chosen repository, including immutable IDs when applicable. [GitHub environment support](https://docs.github.com/en/actions/how-tos/deploy/configure-and-manage-deployments/manage-environments) · [OIDC subject claims](https://docs.github.com/en/actions/reference/security/oidc#immutable-subject-claims)

Use an approved email recipient when checking action-group delivery. Keep credential-bearing webhook URLs out of the rehearsal's plain GitHub variables and evidence.

```bash
sub=$(az account show --query id -o tsv)
region=southafricanorth
arm="https://management.azure.com/subscriptions/$sub"
az account show --query '{state:state,cloud:environmentName,principal:user.type}'
az account list-locations --query "[?name=='$region'].{name:name,zones:availabilityZoneMappings[].logicalZone}"
az rest --method get --url "$arm/providers/Microsoft.Authorization/permissions?api-version=2022-04-01"
az quota list --scope "/subscriptions/$sub/providers/Microsoft.App/locations/$region"
az quota usage list --scope "/subscriptions/$sub/providers/Microsoft.App/locations/$region"
az rest --method get --url "$arm/providers/Microsoft.App/locations/$region/usages?api-version=2026-01-01" \
  --query 'value[].{name:name.value,used:currentValue,limit:limit}' -o table
az sql list-usages --location "$region" -o table
for objective in GP_S_Gen5_2 GP_Gen5_2; do
  az sql db list-editions --location "$region" --service-objective "$objective" \
    --query '[].supportedServiceLevelObjectives[].name' -o tsv
done
az network list-usages --location "$region" -o table
az rest --method get --url "$arm/providers/Microsoft.ContainerInstance/locations/$region/usages?api-version=2023-05-01" \
  --query 'value[].{name:name.value,used:currentValue,limit:limit}' -o table
az provider list --query '[].{provider:namespace,state:registrationState}' -o table
az resource list --query "[?location=='$region'].type" -o tsv | sort | uniq -c
```

Observed on 2026-12-08 on the active AzureCloud subscription. It was enabled, the CLI principal was a user, and the ARM permissions response included `*` with no `notActions`. Both proposed group names were absent. The subscription policy listing returned zero visible assignments. Confirm tenant Graph consent, GitHub approval configuration, any inherited policies and placement capacity at the Stage 2 gate. The current bootstrap plan lists 8 assignable roles and 15 providers for dev. All 15 were registered, as was the Container Instances provider used by the SQL administration deployment script. `Microsoft.Quota` was unregistered, so the generic quota calls failed with `MissingRegistrationForResourceProvider`. The provider-specific queries gave the following usage and limits.

| Check | Read-only result |
| --- | --- |
| Region and availability zones | South Africa North visible with logical zones 1, 2, 3. Both SQL objectives advertised. ARM provider metadata lists Service Bus namespaces, App Configuration stores, DTS schedulers and dashboards in the region. S11 previously exercised prod ACA, SQL and Service Bus zones there. |
| Container Apps | 1/20 managed environments used. Per-environment compute quotas become inspectable once that environment exists. |
| SQL | 1/250 logical servers, 1/40 SQL DB and DW vCores. Plan for two servers and four maximum vCores if stacks overlap. |
| Network | 1/1,000 VNets, 0/5,000 NSGs, 0/65,536 private endpoints, 1/10 Standard regional IPv4 addresses, and zero private DNS zones against the published quota of 1,000. The two publishes contain five and six private endpoints, respectively. |
| Container Instances | 0/100 groups and 0/20 Standard cores for the SQL administration deployment script. |
| Regional inventory and service limits | 0 Service Bus namespaces against the published 1,000 limit and 0 DTS schedulers against the Consumption limit of 10. One existing ACR and no App Configuration stores were visible. Inventory counts are scoped to the caller's visibility. Provider metadata and available quota leave exact SKU placement subject to Azure at deploy time. |

[ACA quotas](https://learn.microsoft.com/en-us/azure/container-apps/quotas) · [Service limits](https://learn.microsoft.com/en-us/azure/azure-resource-manager/management/azure-subscription-service-limits) · [DTS limits](https://learn.microsoft.com/en-us/azure/durable-task/scheduler/durable-task-scheduler)

## Stage 2 sequence after approval

1. **Set clocks and owners.** Assign an operator and independent cleanup owner with ARM deletion and Entra cleanup access. Record UTC `T0` for each environment before the first bootstrap write. Reserve the whole window, including deletion. Start teardown by **dev T0 + 4 hours** and **prod T0 + 2 hours**, or immediately on an unrecoverable failure. Start a separate timer for each group. Hold prod behind required review and bootstrap it just before the approved prod job. Use the baseline run for early prod verification, then run the dev-only changes. For each dev-only run, cancel its pending prod leg once dev has succeeded, so the next run can acquire the workflow concurrency slot. Schedule no new deployment if its 90-minute workflow timeout could outlast the remaining window. The cleanup owner can act if the deploy terminal dies or the operator loses access.
2. **Bootstrap and baseline.** Use a dedicated scratch repository and exact `repo` and OIDC claims. Review `dotnet scripts/bootstrap.cs -- --environment "$env" --subscription "$sub" --tenant "$tenant" --location "$region" --repository "$repo" --oidc-subject "$subject" --what-if`. For the approved live run remove `--what-if` and add `--dev-allowed-ips "$cidr"` for dev or `--prod-reviewers "$reviewer"` for prod. Capture exact app-registration object IDs, deploy identity ID and resource group ID as soon as available. A push to `main` automatically runs dev and then requests prod. Use named local commits for baseline, settings change, its revert, and Billing. Update and approve only the intended jobs. In the deploy log capture OIDC login, `--check-roles`, the `run-migrations` execution starting and succeeding before API/Worker provision, and the post-deploy smoke execution succeeding. If first deploy fails from transient replication, use the workflow's one retry within the time box. Record failed migration execution and unchanged serving revisions if the gate blocks an update.
3. **Prove the baseline and repeat it.** Verify `/health/live` and `/health/ready` return 200 and unauthenticated `GET /v1/orders/<guid>` returns 401. Verify dev ingress from the allowed address and prod internal ingress through the job or approved network path. With a dev Entra principal holding Orders scopes, place a synthetic order and poll GET until `Shipped`. Preserve its ID and the related outbox, Service Bus, worker and DTS signals. Redispatch the same commit while the dev window permits. Expect unchanged resource IDs, no duplicate Graph scopes or Service Bus subscriptions, a successful migration/smoke pair and the original order still readable. Capture configured minimum replicas and worker identity-based KEDA per subscription, prod zone settings and Premium 1 MU, private endpoint connection state and app/Job identity assignments. Run the KEDA burst only with a bounded synthetic workload. Observe backlog and replicas grow and return to minimum. Use the generated `docs/runbooks.md` for a `dlq-replay` dry run, for `audit-erase` against an issued test principal with synthetic audit entries, and for alert queries.
4. **Roll a shared setting and revert it.** In the generated `src/Hosts/Acme.Shop.AppHost/appsettings.json` change only `SharedSettings:Environments:Dev:AzureMonitor:SamplingRatio` from `1.0` to `0.5`. Publish the dev Bicep and verify `AzureMonitor__SamplingRatio` on the API, Worker, migrations, smoke and all other Jobs. Deploy the settings commit. Capture new ready API/Worker revisions, the Job templates and the matching successful executions. Revert the commit and deploy the revert. Expect serving apps and Job templates at `1.0` and the original order intact. Compare the exact environment variable and revision IDs at each checkpoint. Run the checks via declarative redeployment so Jobs and application configurations roll back together. Verify migrations have no App Configuration reference or Data Owner grant in Azure.
5. **Hot-edit runtime configuration in dev.** Capture the unlabeled key `Runtime:Orders:FreeDeliveryThreshold` through Azure App Configuration with `--auth-mode login`. Record absence separately from a failed read. On a clean stack the default is 500. Place a fresh order totaling 300 and expect `freeDelivery=false`. Set the key to `200`, issue requests to trigger refresh and use fresh orders until the response is `true`. Then set `-1`, trigger refresh and verify new orders still receive `true`, the rejected-setting metric/log appears, alert #10 fires, and pre-existing orders retain their values. Restore the previous value with its metadata, or delete the key if absent. Verify a fresh order returns to the original result after refresh. Allow bounded telemetry latency and record any missing alert as unverified. If configured, capture the action group delivery separately. [App Configuration CLI](https://learn.microsoft.com/en-us/cli/azure/appconfig/kv)
6. **Add the second module in dev after the settings revert.** Use the prepared Billing patch or generate `dotnet new boring-module -n Billing --with-example --allow-scripts yes` in the generated checkout after installing `./templates/module`. Add `new Acme.Shop.Billing.BillingModule(),` to `ModuleCatalog.All`, regenerate locks with `dotnet restore -p:RestoreLockedMode=false`, and run `UPDATE_SNAPSHOTS=1 dotnet test --project tests/Acme.Shop.ContractTests`. The prepared patch also declares `billing-schema-check`, a quarter-hour job that reads the Billing items table through its own database identity. Review solution, catalog, lock files, OpenAPI and both `.bicep` trees before deployment. Require the migration execution to succeed, then verify the Billing permissions in Entra, `billing` topic, schema through `POST /v1/billing/items` and GET, `GET /v1/billing/audit`, and the successful scheduled Billing job. Refresh dev sign-in after scope propagation. Verify the original Orders records and workflow still work. Keep the module change additive so an app revert needs no schema down-migration.
7. **Verify prod shape within two hours.** Use the approved baseline commit. Capture OIDC and migration/smoke evidence, private ingress and networking, minimum two replicas per app, provisioned zone-redundant 2-vCore SQL, one Premium Service Bus MU, private Standard App Configuration and configured purge protection. Check DTS remains Consumption. Verify authenticated behavior only from the approved private path within the time box. Keep dev-only mutation checks in dev.

Housekeeping and audit retention run at 02:00 and 02:30 UTC. Orders expiration runs at minute 15 each hour. Record the schedule and the matching scheduled execution where the window includes it. For jobs outside the window, start one execution on demand and record schedule observation as pending. Use a separate synthetic actor for the erasure probe so the preserved Orders audit evidence stays available.

### Evidence commands

Set `rg`, `env`, `sub` and `out` for each checkpoint. Keep an evidence directory per phase and per Git SHA. Export UTC times, commit and workflow run IDs, policy and smoke results, and the following snapshots. Query specific non-secret fields. Store evidence privately and omit tokens, auth headers, connection strings, federated tokens, Aspire deployment-state files, and customer data. Mark failed, timed-out and skipped assertions separately.

After baseline creation, use `az containerapp env list-usages -g "$rg" -n "$aca_env" --subscription "$sub"` and capture the environment's compute usage before any scale probe. Use `az network private-endpoint list -g "$rg" --subscription "$sub" --query '[].{name:name,connections:privateLinkServiceConnections[].privateLinkServiceConnectionState.status}'` to capture approved links. [ACA quota commands](https://learn.microsoft.com/en-us/azure/container-apps/quotas)

```bash
az resource list -g "$rg" --subscription "$sub" --query '[].{name:name,type:type,sku:sku.name}' -o json > "$out/inventory.json"
az deployment group list -g "$rg" --subscription "$sub" \
  --query '[].{name:name,state:properties.provisioningState,time:properties.timestamp}' -o json > "$out/deployments.json"
for app in api worker; do
  az containerapp revision list -g "$rg" -n "$app" --subscription "$sub" \
    --query '[].{name:name,active:properties.active,time:properties.createdTime,health:properties.healthState,settings:properties.template.containers[].env[?name==`AzureMonitor__SamplingRatio`].value}' \
    -o json > "$out/$app-revisions.json"
done
for job in $(az containerapp job list -g "$rg" --subscription "$sub" --query '[].name' -o tsv); do
  az containerapp job show -g "$rg" -n "$job" --subscription "$sub" \
    --query '{name:name,settings:properties.template.containers[].env[?name==`AzureMonitor__SamplingRatio`].value}' \
    -o json > "$out/$job-template.json"
  az containerapp job execution list -g "$rg" -n "$job" --subscription "$sub" \
    --query '[].{name:name,status:properties.status,start:properties.startTime,end:properties.endTime}' \
    -o json > "$out/$job-executions.json"
done
```

For Orders, use the documented Entra auth or dev Scalar sign-in to obtain scope consent. Issue `POST /v1/orders` with a unique `Idempotency-Key` and body `{"customerReference":"phase8-synthetic","deliveryAddress":"verification only","lines":[{"sku":"phase8-test","quantity":1,"unitPrice":300}]}`. Record response status, order ID, correlation ID and only the asserted fields. Repeat the same idempotency key and request to verify the same order ID. Use distinct keys when testing a new setting. Record Azure Monitor timestamps, Orders audit transitions, the dashboard screenshot, namespace metrics, and the job execution timestamps. Use `az monitor activity-log list --resource-group "$rg" --subscription "$sub"` to correlate ARM events. For alert #10 save the Alert state and the matching `customMetrics` sample named `starter.runtime_settings.rejected`.

For the hot edit, obtain `store` from the dev group inventory and confirm its active tenant. Use the same signed-in Data Owner for all commands. Pass the null-label selector when listing. The set and delete commands default to the unlabeled entry. Keep the captured data and its ETag with the evidence. If someone else updates the key during the run, coordinate the restore with that operator before writing again. [App Configuration CLI](https://learn.microsoft.com/en-us/cli/azure/appconfig/kv)

```bash
key=Runtime:Orders:FreeDeliveryThreshold
az appconfig kv list -n "$store" --key "$key" --label '\0' --auth-mode login -o json > "$out/threshold-before.json"
az appconfig kv set -n "$store" --key "$key" --value 200 --auth-mode login --yes
# Observe freeDelivery=true before proceeding.
az appconfig kv set -n "$store" --key "$key" --value=-1 --auth-mode login --yes
# Observe the last valid value and the rejection signal, then restore the captured entry.
# For an originally absent entry in this disposable store:
az appconfig kv delete -n "$store" --key "$key" --auth-mode login --yes
```

Wait for at least one 30-second refresh interval with requests to the API after each change, and check readiness between probes. If requests stop, refresh can wait until the next request. For Billing inspect the generated OpenAPI and Entra permissions before obtaining a fresh token. Send `{"name":"phase8-billing-fixture"}` with a unique idempotency key to the Billing create endpoint, then use the returned ID in the get and audit checks. The Billing job should log `Billing schema check succeeded` and finish `Succeeded`. Compare its identity and cron declaration in the boundary snapshots and match the execution timestamp to the schedule. Retain the patch and the OpenAPI snapshot diff.

### Failure-safe teardown

At the deadline or earlier abort, cancel pending and active runs that could write the target group, including any queued approval for it. Freeze pushes and manual dispatches before cleanup. Verify workflow jobs are terminal, and enumerate Azure deployments still running. Cancel unfinished group deployments where possible and check the state again. Save evidence best-effort within the clock window. Begin cleanup at the deadline even if evidence is incomplete. Check the selected group ID exactly matches `/subscriptions/$sub/resourceGroups/rg-acme-shop-$env`, the recorded run inventory, and the expected subscription and tenant. From the generated checkout run `dotnet scripts/teardown.cs -- --environment "$env" --subscription "$sub" --tenant "$tenant" --repository "$repo" --what-if` before the live run. For an approved cleanup run remove `--what-if`. The script deletes and purges the two exact Entra registrations if present, then deletes the apps, Jobs, ACA environment and group, then clears the generated GitHub environment variables. The script can wait up to 60 minutes for the ACA environment. Treat a slow deletion as ongoing spend.

If Graph fails up front or GitHub fails later, the cleanup owner independently deletes the Azure group. Use an independently authenticated terminal. Remove locks only after verifying ownership, capture the failing operation, and delete apps and Jobs before the ACA environment. Then request group deletion and check through to completion. For example, after rechecking the exact scoped ID and preserving evidence:

```bash
test "$env" = dev || test "$env" = prod || exit 1
rg="rg-acme-shop-$env"
expected="/subscriptions/$sub/resourceGroups/$rg"
actual=$(az group show -n "$rg" --subscription "$sub" --query id -o tsv) || exit 1
test "${actual,,}" = "${expected,,}" || exit 1
az group delete -n "$rg" --subscription "$sub" --yes --no-wait
az group wait -n "$rg" --subscription "$sub" --deleted --interval 30 --timeout 3600
test "$(az group exists -n "$rg" --subscription "$sub")" = false
```

If the group remains in `Deleting`, check resource locks, parent/child deployment operations, ACA environment and private endpoints, and retry from the known inventory. Escalate stuck provider deletion with group and correlation IDs while continuing billing checks. Verify both groups are absent and no owned deployment-script groups, registry, IP, private endpoints, DNS, app/job, Service Bus, SQL or DTS resources remain from the recorded inventory. Reconcile exact Entra object IDs and the scratch repository variables independently, including deleted Graph items if replication delayed purge. Azure soft-deleted prod Key Vault/App Configuration names can remain reserved under purge protection. Record retention and cost status and leave purge protection in effect. Confirm the tenant's shared providers and policy are untouched. Close out only with confirmed group absence and an owner for every remaining residual, then reconcile actual Azure Cost Management charges when available.

## Retail planning estimate

USD public pay-as-you-go, queried 2026-12-08. Model the requested teardown start plus a full hour of deletion lag, for **5 billed dev hours** and **3 billed prod hours**. Allow one billed day each for daily fees. Assume normally 2 lit dev and 4 prod replicas, plus intermittent jobs and scaling, and price replicas as active for budgeting. Verify real CPU/memory allocation with the deployed templates. Assume 0.25 GB Analytics logs, 100 DTS actions, up to 32 GB allocated SQL storage, and under 1 GB of test traffic in each environment. Keep the rehearsal small. Estimates exclude taxes, credits, GitHub charges and chargeable resources outside the two groups.

| Meter | Dev estimate | Prod estimate |
| --- | ---: | ---: |
| SQL compute · serverless $0.699156/vCore-hour at 0.5–2 billed vCores, provisioned $0.407942/h plus $0.244764/h zone redundancy | $1.75–6.99 | $1.96 |
| SQL storage · 32 GB × $0.154 or $0.308/GB-month × hours/730 | $0.03 | $0.04 |
| Service Bus · allow full $10 Standard subscription base conservatively, or $0.0196/h if prorated. Prod Premium at $1.083/MU-hour | $0.10–10.00 | $3.25 |
| App Configuration Developer $0.12/day or Standard $1.20/day and ACR Basic $0.1666/day | $0.29 | $1.37 |
| ACA Consumption · $0.000024/vCPU-s and $0.000003/GiB-s active. Model up to 4 dev or 6 prod continuously active equivalents at 0.5 vCPU and 1 GiB for app plus job allowance | $1.08 | $0.97 |
| Private endpoint/DNS allowance · 5 or 6 endpoints at $0.01/h, 5 or 7 zones at $0.50/month prorated by day, plus limited processing | $0.40 | $0.35 |
| Logs · 0.25 GB × $3.36/GB. DTS · 100 actions × $0.00438. One ACI hour at $0.0546/vCPU-h + $0.006/GB-h with 1 CPU and 1.5 GB. | $1.34 | $1.34 |
| Allowance for alerts, backup/storage operations, public IP, egress and transaction overages | $1.00 | $1.00 |
| **Modeled total** | **$6–21** | **about $10.30** |

Use **$25 dev and $15 prod** as review allowances for the stated workload and delete window. These are planning figures. Each additional hour at the modeled high usage adds roughly $1.70 dev or $2.15 prod before variable usage and daily fee changes. Log bursts add $3.36/GB and a further 1,000 DTS actions add $4.38. Dedicated DTS would add $1.000001/CU-hour in this region. Both publishes use ACA Consumption workload profiles and Basic ACR. NAT is off. The estimates use the regional Retail Prices API for core meters and planning allowances for DNS, Private Link and ancillary usage. Confirm the subscription offer and price treatment before approving spend. [Retail Prices API](https://learn.microsoft.com/en-us/rest/api/cost-management/retail-prices/azure-retail-prices) · [ACA billing](https://learn.microsoft.com/azure/container-apps/billing) · [DTS billing](https://learn.microsoft.com/azure/durable-task/scheduler/durable-task-scheduler-billing) · [Private Link](https://azure.microsoft.com/en-us/pricing/details/private-link/) · [Azure DNS](https://azure.microsoft.com/en-us/pricing/details/dns/)

Requery retail prices using `curl --get 'https://prices.azure.com/api/retail/prices' --data-urlencode 'api-version=2023-01-01-preview' --data-urlencode 'currencyCode=USD' --data-urlencode "\$filter=armRegionName eq 'southafricanorth' and priceType eq 'Consumption' and serviceName eq 'Service Bus'"`. Repeat for `SQL Database`, `App Configuration`, `Azure Container Apps`, `Durable Task Scheduler`, `Log Analytics`, `Azure Monitor`, `Container Instances`, and `contains(productName, 'Container Registry')` for ACR. Follow `NextPageLink` and keep the primary regional meter IDs, effective dates, units and tier minima alongside the estimate.
