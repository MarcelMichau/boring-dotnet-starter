---
description: Start a smoke test in Aspire or Azure Container Apps and check the execution result.
---
# Run a job manually

Use `smoke-test` to check the API without waiting for its schedule. For a job that changes data, first check for a running execution and review its [retry behaviour](../concepts/jobs.md).

## 1. Try it locally

With the AppHost running, find `smoke-test` in the Aspire dashboard's **Resources** list and start it. Open its console logs. Expect a successful exit after a readiness check and an unauthenticated request to a protected endpoint.

## 2. Start a deployed job

For an existing Azure environment, confirm the subscription and substitute your resource group. This starts a billable execution.

```bash
az account show --query '[name,id]'
rg=rg-acme-shop-dev
job=smoke-test
execution=$(az containerapp job start -g "$rg" -n "$job" --query name -o tsv)
echo "$execution"
```

## 3. Check the execution

```bash
az containerapp job execution show -g "$rg" -n "$job" \
  --job-execution-name "$execution" --query properties.status -o tsv
```

Repeat the status check until it finishes. Expect `Succeeded`. For a failure, open the job's execution history and correlate the execution name with its logs. Follow **Job failed** in the generated `docs/runbooks.md`.

For [replay](replay-dead-letters.md) and [audit erasure](erase-audit-identity.md), load the `start_job` Bash function from **Start a job with arguments** in that runbook. Passing `--image` and `--args` directly can replace the whole container definition and lose the job's environment.
