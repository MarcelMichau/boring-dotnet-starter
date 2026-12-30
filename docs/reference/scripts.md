# Scripts and commands

Run the file-based apps from the generated solution root. Review the environment and identity before running setup or teardown.

## Scripts (.NET file-based apps)

```text
scripts/
  Directory.Build.props      # isolates scripts from the solution's analyzer/test settings; keeps CPM
  bootstrap.cs               # one-time Azure + GitHub setup per environment
  teardown.cs                # removes what bootstrap created (after `aspire destroy`)
  dev-token.cs               # mints a local dev token with chosen module permissions, user roles and claims (wraps dotnet user-jwts)
  restore-tools.cs           # dotnet tool restore, retried once for dotnet/sdk#53783 (used by CI)
  shared/                    # Repository.cs, Out.cs, Shell.cs and Tenant.cs are #:include files, excluded from script execution
```

- Run as `dotnet scripts/bootstrap.cs -- --environment dev …` on any OS; on Unix also `./scripts/bootstrap.cs` via shebang (`#!/usr/bin/env -S dotnet --`).
- Packages via `#:package` **without versions** — versions come from the repo's `Directory.Packages.props` (central package management), so scripts and app share one version set.
- `scripts/Directory.Build.props` keeps file-based apps from inheriting app-only settings — implicit build files in parent folders apply to every file-based app beneath them.
- `.gitattributes`: `scripts/**/*.cs text eol=lf`; `.editorconfig` `[scripts/**.cs]`: `end_of_line = lf`, `charset = utf-8`. Shebang execution requires LF and no BOM; a BOM breaks it outright, and some editors add one ([ADR 0027](../adr/0027-write-scripts-as-file-based-apps.md)).
- Lock files, one per script: `scripts/Directory.Build.props` sets `RestorePackagesWithLockFile` and `NuGetLockFilePath=$(MSBuildProjectName).packages.lock.json`, so each script commits its own `<name>.cs.packages.lock.json`. The default path, `scripts/packages.lock.json`, would be shared and overwritten by every script. CI restores in locked mode ([ADR 0027](../adr/0027-write-scripts-as-file-based-apps.md)).
- `scripts/Directory.Build.props` isolates only from the root `Directory.Build.props`. If the solution ever adds a root `Directory.Build.targets`, `scripts/` needs its own too.
- CI (fast job) builds every script (`dotnet build scripts/<name>.cs`) so they can't rot.
- Arguments parsed with `System.CommandLine`; `bootstrap.cs`, `teardown.cs` and `dev-token.cs` support `--what-if` to preview changes.

### `bootstrap.cs` — what it does, per environment

Authenticated as the person running it (`DefaultAzureCredential`: Azure CLI, Visual Studio, etc.; GitHub via `gh auth`). The tenant is resolved from the target subscription and used for every Azure and Graph token. It comes from the challenge ARM returns to an unauthenticated request for the subscription, so no token from the wrong tenant is needed to find it. It is never taken from the CLI's default tenant, which can be a different directory ([ADR 0012](../adr/0012-deploy-as-a-managed-identity-with-oidc.md)).

1. Create resource group `rg-<app>-<env>` in the chosen location.
2. Create a **user-assigned managed identity** as the deploy identity (no app registration or secret needed) with a GitHub OIDC **federated credential**. Use the repository's effective environment subject, including the owner and repository IDs for immutable default claims. Read repository metadata and OIDC settings through `gh`: GitHub's repository OIDC settings report `sub_claim_prefix` for the default template, so the subject is that prefix plus `:environment:<env>`. The issuer defaults to GitHub Actions; `--oidc-issuer` sets another CI system's, exactly as its tokens carry it. The script sends the credential as a generic ARM resource, because the typed SDK model adds a trailing slash to the issuer, which Entra then doesn't match. Accept an exact subject override when the repository uses a custom template or its effective format cannot be determined reliably. Show the issuer and resolved subject in `--what-if`. [GitHub OIDC reference](https://docs.github.com/en/actions/reference/security/oidc#immutable-subject-claims)
3. Azure RBAC on that resource group only: **Contributor** + **Role Based Access Control Administrator** with a condition limiting it to assigning the specific roles the AppHost grants (instead of unconstrained User Access Administrator). The role list is derived from the AppHost: the script runs `aspire publish` for the environment and collects the role definition IDs from the generated role assignments. When the AppHost starts granting a new role, rerun the bootstrap to update the condition. The deploy workflow runs the same check before `aspire deploy`. If a published role is missing from the condition, it fails with a message naming the role and the bootstrap command ([ADR 0012](../adr/0012-deploy-as-a-managed-identity-with-oidc.md)).
4. Microsoft Graph: assign the `Application.ReadWrite.OwnedBy` app role to the deploy identity's service principal. Needs an admin; if the caller lacks rights, the script prints the exact admin step and continues.
5. GitHub (`--ci github`): create the Environment (`prod` with required reviewers from `--prod-reviewers`), set variables `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID` (for `azure/login`), `Azure__SubscriptionId`, `Azure__TenantId`, `Azure__Location`, `Azure__ResourceGroup`, and `Parameters__dev_allowed_ips` from `--dev-allowed-ips`. No secrets are needed. With `--ci none` the script prints the same variables and needs `--oidc-subject`, plus `--oidc-issuer` unless the CI system is GitHub Actions.
6. Wait until the new Azure role assignments and the Graph app role are visible to the deploy identity, because Azure RBAC and Entra are eventually consistent (a first login about 30 s after assignment found no subscriptions; [ADR 0012](../adr/0012-deploy-as-a-managed-identity-with-oidc.md)). Poll with a timeout; on timeout, report that propagation is still pending rather than failing.
7. Print a summary and the next step (`git push` to trigger the first deploy).

The plan names each role from Azure's role definitions when the script is signed in, falling back to a built-in table of the roles the template grants (a `--what-if` run with no Azure sign-in uses only the table), so a role a project adds is shown by name rather than GUID.

Libraries: Azure.Identity, Azure.ResourceManager (+ Resources, ManagedServiceIdentities, Authorization), Microsoft.Graph, System.CommandLine — all Microsoft. GitHub steps shell out to `gh`.

### `teardown.cs` — what it removes, per environment

Run after `aspire destroy`. Deletes the environment's Entra app registrations by `uniqueName` (resource group deletion leaves them behind) and purges them from the directory recycle bin, so the names can be reused ([ADR 0013](../adr/0013-register-entra-applications-as-bicep.md)). Then deletes the container apps and jobs (a direct environment delete is refused with `ManagedEnvironmentHasContainerApps` while any remain, [ADR 0014](../adr/0014-run-migrations-as-a-job-before-rollout.md)), then deletes the Container Apps environment directly and waits until it is gone: during resource group deletion the environment sits in `ScheduledForDelete` and holds the VNet, and only a direct delete moves it on ([ADR 0010](../adr/0010-deploy-from-ci-without-cached-state.md), [ADR 0011](../adr/0011-declare-the-network-in-the-apphost.md), [ADR 0013](../adr/0013-register-entra-applications-as-bicep.md)). Then removes the resource groups. Next it deletes this machine's Aspire deployment state for the environment: every `<env>.json` and `<env>.json.migration` under `~/.aspire/deployments/` (or `$ASPIRE_HOME/deployments/`) that records the same subscription and resource group. A deploy that finds such state treats provisioning as done and fails against the deleted resources. The script matches on content because the folder name is a hash internal to Aspire, which Aspire has changed before. `aspire destroy` clears the same state, but only after it deletes the resource group itself. The script prints the paths and never the contents, which can include prompted secrets ([ADR 0010](../adr/0010-deploy-from-ci-without-cached-state.md)). Finally removes the GitHub environment variables that bootstrap set.

## Related decisions

- [ADR 0005: Enforce template decisions through build and CI](../adr/0005-enforce-template-decisions-through-build-and-ci.md)
- [ADR 0012: Deploy as a managed identity with OIDC and conditioned RBAC](../adr/0012-deploy-as-a-managed-identity-with-oidc.md)
- [ADR 0013: Register Entra applications as Bicep templates in the AppHost](../adr/0013-register-entra-applications-as-bicep.md)
- [ADR 0026: Add modules with a generated item template and post actions](../adr/0026-add-modules-with-a-generated-item-template.md)
- [ADR 0027: Write scripts as .NET file-based apps](../adr/0027-write-scripts-as-file-based-apps.md)
