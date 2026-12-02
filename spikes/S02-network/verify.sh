#!/usr/bin/env bash
# S02 checks, run as the deploy identity after `aspire deploy`. SPIKE_PROFILE = dev | prod.
set -uo pipefail
fail=0; pass() { echo "PASS: $*"; }; bad() { echo "FAIL: $*"; fail=1; }
rg=$Azure__ResourceGroup; p=$SPIKE_PROFILE; o=$([ "$p" = prod ] && echo 20 || echo 10)
res() { az resource list -g "$rg" --resource-type "$1" -o json; }
show() { az resource show --ids "$(res "$1" | jq -r '.[0].id')" -o json; }

echo "== 1. VNet, subnets, NSGs"
vnet=$(az network vnet show --ids "$(res Microsoft.Network/virtualNetworks | jq -r '.[0].id')" -o json)
[ "$(jq -r '.addressSpace.addressPrefixes[0]' <<<"$vnet")" = "10.$o.0.0/16" ] && pass "VNet 10.$o.0.0/16" || bad "VNet prefix"
for s in "aca 10.$o.0.0/23 Microsoft.App/environments" "private-endpoints 10.$o.2.0/24 -" "deployment-scripts 10.$o.3.0/27 Microsoft.ContainerInstance/containerGroups"; do
  read -r name prefix deleg <<<"$s"
  sub=$(jq --arg n "$name" '.subnets[] | select(.name==$n)' <<<"$vnet")
  got_deleg=$(jq -r '.delegations[0].serviceName // "-"' <<<"$sub"); nsg=$(jq -r '.networkSecurityGroup.id // ""' <<<"$sub")
  if [ "$(jq -r .addressPrefix <<<"$sub")" = "$prefix" ] && [ "$got_deleg" = "$deleg" ] && [ -n "$nsg" ]; then
    pass "subnet $name $prefix delegation=$got_deleg nsg=${nsg##*/}"
  else bad "subnet $name: $(jq -c '{addressPrefix, d: .delegations[0].serviceName, nsg: .networkSecurityGroup.id}' <<<"$sub")"; fi
done

echo "== 2. Container Apps environment"
env=$(az containerapp env show --ids "$(res Microsoft.App/managedEnvironments | jq -r '.[0].id')" -o json)
echo "  $(jq -c '{internal: .properties.vnetConfiguration.internal, subnet: (.properties.vnetConfiguration.infrastructureSubnetId | split("/") | last), profiles: [.properties.workloadProfiles[].workloadProfileType], staticIp: .properties.staticIp}' <<<"$env")"
want_internal=$([ "$p" = prod ] && echo true || echo false)
[ "$(jq -r '.properties.vnetConfiguration.internal // false' <<<"$env")" = "$want_internal" ] && pass "environment internal=$want_internal" || bad "environment internal flag"
jq -e '[.properties.workloadProfiles[].workloadProfileType] | index("Consumption")' <<<"$env" >/dev/null && pass "workload profiles environment (Consumption)" || bad "not a workload profiles environment"

echo "== 3-5. Private endpoints, DNS zones, public access, SKUs"
echo "  private endpoints: $(res Microsoft.Network/privateEndpoints | jq -c '[.[].name]')"
echo "  private DNS zones: $(res Microsoft.Network/privateDnsZones | jq -c '[.[].name]')"
for t in Microsoft.Sql/servers Microsoft.KeyVault/vaults; do
  [ "$(show $t | jq -r .properties.publicNetworkAccess)" = Disabled ] && pass "$t public access Disabled" || bad "$t public access"
done
redis=$(show Microsoft.Cache/redisEnterprise); echo "  redis: $(jq -c '{sku: .sku.name, publicNetworkAccess: .properties.publicNetworkAccess}' <<<"$redis")"
[ "$(jq -r .properties.publicNetworkAccess <<<"$redis")" = Disabled ] && pass "Managed Redis public access Disabled" || bad "Managed Redis public access"
ac=$(show Microsoft.AppConfiguration/configurationStores); echo "  appConfig: $(jq -c '{sku: .sku.name, pna: .properties.publicNetworkAccess, disableLocalAuth: .properties.disableLocalAuth}' <<<"$ac")"
sb=$(show Microsoft.ServiceBus/namespaces); echo "  serviceBus: $(jq -c '{sku: .sku.name, pna: .properties.publicNetworkAccess, zoneRedundant: .properties.zoneRedundant, disableLocalAuth: .properties.disableLocalAuth}' <<<"$sb")"
if [ "$p" = prod ]; then
  [ "$(jq -r .sku.name <<<"$sb")" = Premium ] && [ "$(jq -r .properties.publicNetworkAccess <<<"$sb")" = Disabled ] && pass "Service Bus Premium, public access Disabled" || bad "prod Service Bus"
  [ "$(jq -r .sku.name <<<"$ac")" = standard ] && [ "$(jq -r .properties.publicNetworkAccess <<<"$ac")" = Disabled ] && pass "App Configuration standard, private only" || bad "prod App Configuration"
else
  [ "$(jq -r .sku.name <<<"$sb")" = Standard ] && [ "$(jq -r .properties.publicNetworkAccess <<<"$sb")" = Enabled ] && pass "Service Bus Standard, public" || bad "dev Service Bus"
  if [ "$(jq -r .sku.name <<<"$ac")" = developer ] && [ "$(jq -r .properties.publicNetworkAccess <<<"$ac")" = Enabled ] && [ "$(jq -r .properties.disableLocalAuth <<<"$ac")" = true ]; then
    pass "App Configuration developer, private endpoint + public, Entra-only"
  else bad "dev App Configuration"; fi
fi
vault=$(show Microsoft.KeyVault/vaults | jq -r .properties.vaultUri)
code=$(curl -s -o /tmp/kv -w '%{http_code}' "${vault}secrets/probe-secret?api-version=7.4" -H "Authorization: Bearer $(az account get-access-token --resource https://vault.azure.net --query accessToken -o tsv)")
[ "$code" = 403 ] && pass "Key Vault refuses the runner on its public endpoint (403 $(jq -r .error.code /tmp/kv 2>/dev/null))" || bad "Key Vault from runner -> $code $(head -c 300 /tmp/kv)"

echo "== 6. API ingress"
app=$(az containerapp show --ids "$(res Microsoft.App/containerApps | jq -r '.[] | select(.name | endswith("-api")) | .id')" -o json)
echo "  ingress: $(jq -c '.properties.configuration.ingress | {external, fqdn, ipSecurityRestrictions}' <<<"$app")"
fqdn=$(jq -r .properties.configuration.ingress.fqdn <<<"$app")
if [ "$p" = dev ]; then
  [ "$(jq -r '.properties.configuration.ingress.ipSecurityRestrictions[0].ipAddressRange' <<<"$app")" = "$Parameters__devallowedip" ] && pass "IP allow rule = $Parameters__devallowedip" || bad "IP allow rule"
fi

echo "== 7. SQL deployment script"
for id in $(res Microsoft.Resources/deploymentScripts | jq -r '.[].id'); do
  ds=$(az resource show --ids "$id" -o json)
  sn=$(jq -r '(.properties.containerSettings.subnetIds // [])[0].id // "" | split("/") | last' <<<"$ds")
  [ "$(jq -r .properties.provisioningState <<<"$ds")" = Succeeded ] && pass "deployment script $(jq -r .name <<<"$ds") succeeded, subnet=$sn" || bad "deployment script $(jq -c '{name, s: .properties.provisioningState}' <<<"$ds")"
done

echo "== 8. API reaches every dependency over private endpoints"
name=$(jq -r .name <<<"$app"); probe=""
for i in $(seq 1 20); do
  probe=$(az containerapp logs show -n "$name" -g "$rg" --type console --tail 300 --format text 2>/dev/null | grep -o 'S02-PROBE {.*' | tail -1 | sed 's/^S02-PROBE //')
  [ -n "$probe" ] && break; sleep 15
done
if [ "$p" = dev ]; then
  live=$(curl -s --max-time 90 "https://$fqdn/probe")
  if [ -n "$live" ]; then probe=$live; echo "  (dev: live /probe from the allowed runner IP)"; fi
fi
echo "  probe: $probe"
for dep in sql keyVault appConfig redis serviceBus; do
  want_private=true; [ "$p" = dev ] && [ "$dep" = serviceBus ] && want_private=false
  r=$(jq -c --arg d "$dep" '.[$d]' <<<"$probe" 2>/dev/null)
  if [ "$(jq -r .ok <<<"$r" 2>/dev/null)" = true ] && [ "$(jq -r .isPrivate <<<"$r")" = "$want_private" ]; then
    pass "$dep reachable, private=$want_private ($(jq -r .ip <<<"$r"); $(jq -r .detail <<<"$r"))"
  else bad "$dep: $r"; fi
done
exit $fail
