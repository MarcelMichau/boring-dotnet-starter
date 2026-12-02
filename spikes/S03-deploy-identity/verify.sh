#!/usr/bin/env bash
# S03 checks, run as the deploy identity after azure/login (OIDC).
set -uo pipefail
fail=0
pass() { echo "PASS: $*"; }
bad()  { echo "FAIL: $*"; fail=1; }
scope="/subscriptions/$AZURE_SUBSCRIPTION_ID/resourceGroups/$AZURE_RESOURCE_GROUP"
role_put() { # role-guid -> prints HTTP status
  local id; id=$(cat /proc/sys/kernel/random/uuid)
  az rest --method put --only-show-errors \
    --url "https://management.azure.com$scope/providers/Microsoft.Authorization/roleAssignments/$id?api-version=2022-04-01" \
    --body "{\"properties\":{\"roleDefinitionId\":\"/subscriptions/$AZURE_SUBSCRIPTION_ID/providers/Microsoft.Authorization/roleDefinitions/$1\",\"principalId\":\"$DEPLOY_PRINCIPAL_ID\",\"principalType\":\"ServicePrincipal\"}}" \
    --query id -o tsv 2>/tmp/err && return 0
  cat /tmp/err; return 1
}

echo "== RBAC condition"
if acr=$(role_put 7f951dda-4ed3-4680-a7ca-43fe172d538d); then pass "AcrPull assignment allowed"; else bad "AcrPull assignment denied"; fi
if role_put 8e3af657-a8ff-443c-a75c-2fe8c4bcb635 >/dev/null; then bad "Owner assignment allowed"; else grep -q AuthorizationFailed /tmp/err && pass "Owner assignment denied (AuthorizationFailed)" || bad "Owner denied for another reason"; fi
if role_put f58310d9-a9f6-439a-9e8d-f62e7b41a168 >/dev/null; then bad "RBAC Administrator self-escalation allowed"; else pass "RBAC Administrator self-escalation denied"; fi
if [ -n "${acr:-}" ]; then az rest --method delete --url "https://management.azure.com$acr?api-version=2022-04-01" && pass "AcrPull assignment deleted" || bad "AcrPull delete denied"; fi

echo "== Graph token"
token=$(az account get-access-token --resource-type ms-graph --query accessToken -o tsv)
payload=$(cut -d. -f2 <<<"$token" | tr '_-' '/+'); while [ $(( ${#payload} % 4 )) -ne 0 ]; do payload+="="; done
roles=$(base64 -d <<<"$payload" | jq -c '.roles')
echo "roles claim: $roles"
jq -e 'index("Application.ReadWrite.OwnedBy")' <<<"$roles" >/dev/null && pass "token carries Application.ReadWrite.OwnedBy" || bad "role missing from token"
g() { curl -sS -o /tmp/body -w '%{http_code}' -H "Authorization: Bearer $token" -H 'Content-Type: application/json' "$@"; }
G=https://graph.microsoft.com/v1.0

echo "== Own app registration"
code=$(g -X POST "$G/applications" -d "{\"displayName\":\"spike-03-owned-$GITHUB_RUN_ID\",\"signInAudience\":\"AzureADMyOrg\"}")
[ "$code" = 201 ] && pass "create application ($code)" || { bad "create application ($code)"; cat /tmp/body; exit 1; }
app_id=$(jq -r .id /tmp/body); client_id=$(jq -r .appId /tmp/body)
# Entra is eventually consistent: reads right after a write can hit a replica without the new object.
retry() { local want=$1 i; shift; for i in $(seq 1 30); do code=$("$@"); [ "$code" = "$want" ] && { echo "  $i attempt(s)" >&2; return 0; }; echo "  attempt $i: $code $(jq -c '.error.message' /tmp/body 2>/dev/null)" >&2; sleep 10; done; return 1; }
if retry 200 g "$G/applications/$app_id/owners?\$select=id"; then owners=$(jq -r '[.value[].id]|join(",")' /tmp/body); else owners="(read failed: $code)"; fi
[[ "$owners" == *"$DEPLOY_PRINCIPAL_ID"* ]] && pass "deploy identity is owner ($owners)" || bad "owners: $owners"

start=$(date +%s); attempt=0
while :; do
  attempt=$((attempt+1)); code=$(g -X POST "$G/servicePrincipals" -d "{\"appId\":\"$client_id\"}")
  [ "$code" = 201 ] && break
  echo "  attempt $attempt: $code $(jq -c .error.message /tmp/body)"
  [ $(( $(date +%s) - start )) -gt 300 ] && break; sleep 10
done
[ "$code" = 201 ] && pass "create service principal after $attempt attempt(s), $(( $(date +%s) - start ))s" || bad "create service principal ($code)"
sp_id=$(jq -r '.id // empty' /tmp/body)

scope_id=$(cat /proc/sys/kernel/random/uuid)
code=$(g -X PATCH "$G/applications/$app_id" -d "{\"identifierUris\":[\"api://$client_id\"],\"api\":{\"oauth2PermissionScopes\":[{\"id\":\"$scope_id\",\"value\":\"spike.read\",\"type\":\"User\",\"isEnabled\":true,\"adminConsentDisplayName\":\"Spike read\",\"adminConsentDescription\":\"Spike read\"}]}}")
[ "$code" = 204 ] && pass "update owned application: identifierUri + scope ($code)" || { bad "update owned application ($code)"; cat /tmp/body; }

echo "== Foreign app registration"
code=$(g -X PATCH "$G/applications/$FOREIGN_APP_OBJECT_ID" -d '{"notes":"spike-03 should not be able to write this"}')
[ "$code" = 403 ] && pass "update foreign application denied ($code)" || { bad "update foreign application returned $code"; cat /tmp/body; }

echo "== Cleanup"
[ -n "$sp_id" ] && { retry 204 g -X DELETE "$G/servicePrincipals/$sp_id" && pass "delete service principal" || bad "delete service principal ($code)"; }
code=$(g -X DELETE "$G/applications/$app_id"); [ "$code" = 204 ] && pass "delete owned application ($code)" || bad "delete owned application ($code)"
exit $fail
