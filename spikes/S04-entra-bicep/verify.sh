#!/usr/bin/env bash
# S04 checks, run as the S03 deploy identity after `aspire deploy --environment dev`.
set -uo pipefail
fail=0; pass() { echo "PASS: $*"; }; bad() { echo "FAIL: $*"; fail=1; }

app=$(az containerapp list -g "$Azure__ResourceGroup" -o json | jq -er '[.[] | select(.name | startswith("s04-dev-api"))][0]')
fqdn=$(jq -er '.properties.configuration.ingress.fqdn' <<<"$app")
echo "API: https://$fqdn"
echo "Container app env vars:"; jq -r '.properties.template.containers[0].env[] | select((.name | startswith("AzureAd")) or .name == "DocsClientId") | "  \(.name)=\(.value // .secretRef)"' <<<"$app" 2>/dev/null || true

for i in $(seq 1 30); do cfg=$(curl -sf --max-time 15 "https://$fqdn/") && break; sleep 5; done
echo "API config: $cfg"
client_id=$(jq -r .clientId <<<"$cfg"); audience=$(jq -r .audience <<<"$cfg"); docs_id=$(jq -r .docsClientId <<<"$cfg")
[[ "$client_id" =~ ^[0-9a-f-]{36}$ ]] && pass "apiClientId output reached the API" || bad "clientId=$client_id"
[ "$audience" = "$client_id" ] && pass "audience output = API client ID (v2 aud)" || bad "audience=$audience"
[ "$(jq -r .tenantId <<<"$cfg")" = "$AZURE_TENANT_ID" ] && pass "tenantId output reached the API" || bad "tenantId"

code=$(curl -s -o /dev/null -w '%{http_code}' "https://$fqdn/secure"); [ "$code" = 401 ] && pass "/secure without token -> 401" || bad "/secure without token -> $code"
resource_uri=api://spike-04-api-dev
tok=$(az account get-access-token --resource "$resource_uri" --query accessToken -o tsv)
claims() { local p; p=$(cut -d. -f2 <<<"$1" | tr '_-' '/+'); while [ $(( ${#p} % 4 )) -ne 0 ]; do p+="="; done; base64 -d <<<"$p"; }
echo "token claims: $(claims "$tok" | jq -c '{aud, iss, ver, roles, azp, appid}')"
for i in 1 2 3 4 5 6; do
  code=$(curl -s -D /tmp/h -o /tmp/b -w '%{http_code}' -H "Authorization: Bearer $tok" "https://$fqdn/secure")
  [ "$code" = 200 ] && break
  echo "  attempt $i: $code $(grep -i '^www-authenticate' /tmp/h | tr -d '\r')"; sleep 20
  tok=$(az account get-access-token --resource "$resource_uri" --query accessToken -o tsv)
done
[ "$code" = 200 ] && pass "/secure with token for $resource_uri -> 200 $(cat /tmp/b)" || bad "/secure with token -> $code"

gt=$(az account get-access-token --resource-type ms-graph --query accessToken -o tsv)
graph() { curl -s -H "Authorization: Bearer $gt" "https://graph.microsoft.com/v1.0/$1"; }
apiApp=$(graph "applications(uniqueName='spike-04-api-dev')?\$select=appId,identifierUris,api,appRoles")
echo "API app: $(jq -c '{appId, identifierUris, v: .api.requestedAccessTokenVersion, scopes: [.api.oauth2PermissionScopes[] | {value, id}], roles: [.appRoles[] | {value, id}], preAuth: .api.preAuthorizedApplications}' <<<"$apiApp")"
[ "$(jq -r .appId <<<"$apiApp")" = "$client_id" ] && pass "API app found by uniqueName" || bad "API app lookup"
[ "$(jq -r '.identifierUris[0]' <<<"$apiApp")" = "$resource_uri" ] && pass "identifierUri api://<uniqueName> accepted by tenant policy" || bad "identifierUris"
want=$(tr ',' '\n' <<<"$EXPECTED_PERMISSIONS" | sort | jq -Rsc 'split("\n")|map(select(.!=""))')
[ "$(jq -c '[.api.oauth2PermissionScopes[].value]|sort' <<<"$apiApp")" = "$want" ] && pass "scopes = $want" || bad "scopes differ from $want"
want_roles=$(jq -c 'map(. + ".all")' <<<"$want")
[ "$(jq -c '[.appRoles[].value]|sort' <<<"$apiApp")" = "$want_roles" ] && pass "app roles = $want_roles" || bad "app roles differ from $want_roles"
graph "servicePrincipals(appId='$client_id')?\$select=id" | jq -e .id >/dev/null && pass "API service principal exists" || bad "API service principal missing"

docs=$(graph "applications(uniqueName='spike-04-docs-dev')?\$select=appId,spa")
echo "Docs client: $(jq -c . <<<"$docs")"
[ "$(jq -r .appId <<<"$docs")" = "$docs_id" ] && pass "docsClientId output reached the API" || bad "docs client id"
[ "$(jq -r '.spa.redirectUris[0]' <<<"$docs")" = "https://$fqdn/scalar/" ] && pass "docs SPA redirect = API endpoint + /scalar/" || bad "docs redirect != https://$fqdn/scalar/"
[ "$(jq -r '.api.preAuthorizedApplications[0].appId' <<<"$apiApp")" = "$docs_id" ] && pass "docs client pre-authorised on API scopes" || bad "pre-authorisation"
exit $fail
