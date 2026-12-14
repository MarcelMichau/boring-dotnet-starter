---
description: Check OIDC settings, environment variables and production approvals before deploying.
---
# Configure GitHub Actions

Use the generated GitHub workflows and a [bootstrapped dev environment](prepare-azure.md). Before triggering Deploy, decide whether production is ready. The workflow proceeds to prod automatically after dev succeeds unless a protection rule stops it.

## 1. Check the environment variables

In **Settings → Environments → dev**, inspect the variables created by bootstrap. Compare them with `.github/workflows/deploy-environment.yml`.

| Used by | Variables |
| --- | --- |
| Azure login | `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID` |
| Aspire | `Azure__SubscriptionId`, `Azure__TenantId`, `Azure__Location`, `Azure__ResourceGroup` |
| Dev ingress | `Parameters__dev_allowed_ips` |

The workflow needs `id-token: write` to exchange a GitHub OIDC token for Azure access. Keep runtime credentials out of Actions. Use [provider secrets](manage-secrets.md) for them.

## 2. Protect production

For a dev-only trial, omit the `prod` job from `.github/workflows/deploy.yml` before the first push to `main`. Otherwise, bootstrap production separately. Confirm the current Azure subscription and enter a real reviewer login or `org/team`.

```bash
subscription=$(az account show --query id -o tsv)
read -rp 'Production reviewer: ' reviewer
prod=(--environment prod --subscription "$subscription" --location westeurope --prod-reviewers "$reviewer")
dotnet scripts/bootstrap.cs -- "${prod[@]}" --what-if
```

Review the production costs and target. If approved, run `dotnet scripts/bootstrap.cs -- "${prod[@]}"`. Verify **Required reviewers** is enforced on `prod` in GitHub before enabling its job. If unavailable, keep the job disabled.

## 3. Verify the workflow

Check `deploy.yml` passes the matching environment to each reusable workflow and `prod` has `needs: dev`. Confirm the [deployment](deploy-to-azure.md) reaches the dev smoke test and production waits for approval. If login fails, compare the environment name and federated subject against the bootstrap preview.
