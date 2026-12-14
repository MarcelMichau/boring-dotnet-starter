---
description: Preview and bootstrap a development environment with scoped deployment access.
---
# Prepare Azure

Bootstrap one dev environment for a generated solution with GitHub Actions. You need a GitHub repository you can administer, permission to create resource groups and assign roles, and an Entra admin for the Graph grant. Azure resources can incur charges. For local work use the [quickstart](../getting-started/quickstart.md).

## 1. Identify the target

From the generated repository in Bash, sign in and confirm the account, subscription and repository.

```sh
az login
az account show --query '[name,id,tenantId]'
gh auth status
gh repo view --json nameWithOwner
```

If necessary, use `az account set --subscription` with the intended ID and `gh auth login`. Choose a [region and environment configuration](../reference/environments.md) that support your services. The example uses West Europe.

## 2. Preview setup

Enter your approved public egress address in CIDR form, such as `192.0.2.1/32`. That example is reserved for documentation. Use your actual address.

```bash
subscription=$(az account show --query id -o tsv)
read -rp 'Dev egress CIDR: ' cidr
dev=(--environment dev --subscription "$subscription" --location westeurope --dev-allowed-ips "$cidr")
dotnet scripts/bootstrap.cs -- "${dev[@]}" --what-if
```

Check the tenant, `rg-acme-shop-dev`, repository, OIDC subject and roles. The script derives role requirements from Aspire publish output. If the repository uses custom OIDC claims, confirm the exact subject with its administrator before supplying `--oidc-subject`.

## 3. Apply the reviewed setup

Only after approval, run in the same shell.

```bash
dotnet scripts/bootstrap.cs -- "${dev[@]}"
```

Expect a resource group, deploy identity, scoped role assignments and GitHub environment variables. If the script prints an admin step, have the Entra admin grant `Application.ReadWrite.OwnedBy` to the deploy identity before deployment. Allow role assignments to propagate. Rerun bootstrap when the AppHost requires additional roles.

Next, [check GitHub Actions](github-actions.md). See [bootstrap behaviour](../reference/scripts.md) for other CI providers.
