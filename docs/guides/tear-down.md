---
description: Preview removal and check for remaining Azure resources, registrations and deployment variables.
---
# Tear down an environment

Use this procedure only for an environment you are authorised to delete. Teardown deletes the resource group and its data, removes and purges app registrations, and requests purge of eligible Key Vaults. It deletes this machine's Aspire deployment state for the environment and removes deployment variables from GitHub.

## 1. Stop deployments and inspect the target

Pause the Deploy workflow and wait for active runs to finish. From the generated repository, verify the subscription, repository and resources. Replace `rg-acme-shop-dev` if your solution has another name.

```bash
az account show --query '[name,id,tenantId]'
gh repo view --json nameWithOwner
subscription=$(az account show --query id -o tsv)
az resource list -g rg-acme-shop-dev --query '[].name' -o tsv
dotnet scripts/teardown.cs -- --environment dev --subscription "$subscription" --what-if
```

Stop if names differ, the group contains shared resources or required backups are missing. The script targets the entire group. If you use Aspire destroy, run it before the final cleanup and review the preview again.

## 2. Remove the reviewed environment

After confirming deletion and recovery requirements, use the same shell and subscription.

```bash
dotnet scripts/teardown.cs -- --environment dev --subscription "$subscription"
```

## 3. Check for remaining resources

Run `az group exists --name rg-acme-shop-dev --subscription "$subscription"`. Expect `false`. Check the Entra registration results and GitHub environment variables separately. If a registration has yet to reach the recycle bin, follow the script's rerun guidance. A purge-protected vault name stays reserved until its scheduled purge date.

The script also lists the Aspire deployment state files it deleted. Aspire keeps them under `~/.aspire/deployments/` (or `$ASPIRE_HOME/deployments/`) after every deploy from this machine, and a deploy that finds them skips provisioning. The script finds them by the subscription and resource group they record, and prints only their paths, because they can hold prompted secrets. Teardown on another machine, or a resource group deleted another way, leaves that machine's files in place. Run teardown there with `--what-if` to list them, then delete them, or run that machine's next deploy with `aspire deploy --clear-cache`. That deploy doesn't save state.

Keep deployment disabled until you deliberately [bootstrap the environment](prepare-azure.md) again.

## 4. Redeploy later

The first deploy after teardown provisions everything again. The container registry gets the same name, because it's derived from the resource group. If `login-to-acr-*` fails with `Name or service not known` straight after the registry is created, the local DNS resolver is still caching an earlier miss for that name. Wait a few minutes or flush the resolver's cache, then run the deploy again.
