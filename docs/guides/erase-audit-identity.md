---
description: Run an approved audit erasure and verify which identifying fields changed.
---
# Erase an audit identity

Use the deployed `audit-erase` job for an authorised request to remove an actor's identifiers from module audit entries. This operation is irreversible. Check your generated `docs/data-handling.md` for other stores and retention policies.

## 1. Verify the actor and environment

Confirm the tenant and subscription against the request. In a private Bash session resolve the verified user principal name to its Entra object ID.

```bash
az account show --query '[name,id,tenantId]'
read -rp 'Verified user principal name: ' upn
oid=$(az ad user show --id "$upn" --query id -o tsv)
```

Stop if lookup fails, the ID is empty or the account cannot be confirmed independently. Never substitute an email address for the ID.

## 2. Start one execution

Load the `start_job` function from **Start a job with arguments** in your generated `docs/runbooks.md`. It requires Bash and `jq`. Confirm the resource group and approval before running.

```bash
rg=rg-acme-shop-dev
start_job "$rg" audit-erase job audit-erase "AuditErase:ActorId=${oid:?Missing actor ID}"
unset oid upn
```

## 3. Verify the scope

[Check the execution](run-a-job.md#3-check-the-execution) using `job=audit-erase` and its returned name. Inspect counts per module. If all are zero, recheck the request and environment before taking further action.

Matching `ActorId` and `OnBehalfOfId` values now read `erased`. The [audit history](../reference/audit.md) remains. Telemetry expires according to workspace retention. Record the execution name and outcome in the approved request system and track any remaining data separately.
