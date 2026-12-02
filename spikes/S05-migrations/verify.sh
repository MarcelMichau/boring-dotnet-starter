#!/usr/bin/env bash
# S05 checks after `aspire deploy`: did the migration job finish before the API revision, and did a
# failing migration stop the rollout?
set -uo pipefail
fail=0; pass() { echo "PASS: $*"; }; bad() { echo "FAIL: $*"; fail=1; }
rg=$Azure__ResourceGroup; v=$SpikeSchemaVersion
job=s05-dev-migrations; app=s05-dev-api

echo "Job executions (newest first):"
execs=$(az containerapp job execution list -n "$job" -g "$rg" -o json)
jq -r 'sort_by(.properties.startTime) | reverse | .[] | "  \(.name) \(.properties.status) start=\(.properties.startTime) end=\(.properties.endTime)"' <<<"$execs"
last=$(jq 'sort_by(.properties.startTime) | last' <<<"$execs")

echo "API revisions (newest first):"
revs=$(az containerapp revision list -n "$app" -g "$rg" --all -o json)
jq -r 'sort_by(.properties.createdTime) | reverse | .[] | "  \(.name) created=\(.properties.createdTime) active=\(.properties.active) traffic=\(.properties.trafficWeight) health=\(.properties.healthState) env=\([.properties.template.containers[0].env[]? | select(.name=="ExpectedVersion") | .value] | first)"' <<<"$revs"
newest=$(jq 'sort_by(.properties.createdTime) | last' <<<"$revs")
fqdn=$(az containerapp show -n "$app" -g "$rg" --query properties.configuration.ingress.fqdn -o tsv)
api=$(curl -s --max-time 30 "https://$fqdn/"); echo "API: $api"

if [ "$FAIL_MIGRATION" = true ]; then
  [ "$DEPLOY_OUTCOME" = failure ] && pass "aspire deploy failed" || bad "aspire deploy outcome $DEPLOY_OUTCOME"
  [ "$(jq -r .properties.status <<<"$last")" = Failed ] && pass "latest job execution Failed ($(jq -r .name <<<"$last"))" || bad "latest execution $(jq -r .properties.status <<<"$last")"
  started=$(jq -r .properties.startTime <<<"$last")
  [[ "$(jq -r .properties.createdTime <<<"$newest")" < "$started" ]] && pass "no API revision created after the failed migration started" || bad "an API revision was created after the failed migration"
  [ "$(jq -r '[.properties.template.containers[0].env[]? | select(.name=="ExpectedVersion") | .value] | first' <<<"$newest")" != "$v" ] && pass "newest API revision is not the v$v build" || bad "a v$v API revision exists"
  [ -n "$api" ] && [ "$(jq -r .expectedVersion <<<"$api")" = "$(jq -r .schemaVersion <<<"$api")" ] && pass "previous API keeps serving: $api" || bad "API not serving the previous version"
else
  [ "$DEPLOY_OUTCOME" = success ] && pass "aspire deploy succeeded" || bad "aspire deploy outcome $DEPLOY_OUTCOME"
  [ "$(jq -r .properties.status <<<"$last")" = Succeeded ] && pass "latest job execution Succeeded" || bad "latest execution $(jq -r .properties.status <<<"$last")"
  ended=$(jq -r .properties.endTime <<<"$last"); created=$(jq -r .properties.createdTime <<<"$newest")
  [[ "$ended" < "$created" ]] && pass "migration ended $ended before the API revision was created $created" || bad "API revision $created not after migration end $ended"
  [ "$(jq -r .schemaVersion <<<"$api")" = "$v" ] && [ "$(jq -r .expectedVersion <<<"$api")" = "$v" ] && pass "API serves v$v against schema v$v" || bad "API: $api"
fi
exit $fail
