# 0010. Deploy from CI with `aspire deploy` and no cached state

- **Status:** Accepted
- **Date:** 2026-12-02
- **Related:** [Environments: CI/CD](../reference/deployment.md#cicd-github-actions), [ADR 0012](0012-deploy-as-a-managed-identity-with-oidc.md)

## Context

The whole delivery model rests on running `aspire deploy --environment <env> --non-interactive` from GitHub Actions. Aspire's deployment state cache stores prompted values, which can include secrets, in plain text. That cache must not be persisted in CI, so every run starts from a fresh runner with no `~/.aspire/deployments` state.

## Decision

- Deploy with `aspire deploy --environment <dev|prod> --non-interactive` from GitHub Actions. Supply every input through environment variables: `Azure__SubscriptionId`, `Azure__Location`, `Azure__ResourceGroup`, `Azure__TenantId` and `Parameters__*`.
- Sign in with `azure/login` over OIDC. Aspire uses the Azure CLI credential that this produces.
- Never cache Aspire deployment state between runs.
- `--environment dev` and `--environment prod` from one AppHost produce separately named resources in separate resource groups.
- A repeat deploy must keep resource identities and data unchanged. ARM may reapply the templates.

## Alternatives considered

- **Commit a non-secret deployment state file per environment.** Not needed: stateless deploys work.
- **`aspire publish` plus `az deployment group create` and image push steps.** This works but gives up most of what `aspire deploy` does for us.

## Consequences

- Each deploy reapplies the infrastructure templates. Resources and data survive, but each run records new ARM deployments.
- A federated credential's subject must match GitHub's token exactly. Repositories created after 2026-07-15 get immutable owner and repository IDs in the default subject (`repo:OWNER@OWNER-ID/REPO@REPO-ID:environment:<env>`). `bootstrap.cs` resolves this per repository; see [ADR 0012](0012-deploy-as-a-managed-identity-with-oidc.md).
- GitHub's required-reviewer protection depends on the plan and the repository's visibility. The prod approval gate needs a repository that supports it.
- A deploy from a workstation does save state, and a later deploy from that machine reuses it and treats recorded provisioning steps as done. After the resource group is deleted, that state makes the next deploy fail against resources that no longer exist. `scripts/teardown.cs` deletes the environment's state files on the machine that runs it. It finds them by the subscription and resource group they record. Aspire has no command that only clears state. `aspire destroy` clears it after deleting the resource group, and `aspire deploy --clear-cache` clears it and then deploys without saving. The folder name is an AppHost hash internal to Aspire.
- Overriding a SQL database to the Basic SKU must call `WithDefaultAzureSku()` first. Otherwise Aspire's free-offer settings stay in the Bicep and Azure rejects the database with `ProvisioningDisabled`.

## Evidence

Spike S01 (2026-12-02), on .NET SDK 11.0.100 and Aspire CLI 17.0.0. Dev and prod seeds ran from fresh GitHub-hosted runners that asserted no local state, with no prompts. A dev redeploy from a third fresh runner returned the original SQL marker. All 13 Azure resource IDs and the database creation timestamp were unchanged, while Azure recorded new deployments for each resource. The original criterion of "no reprovisioning" was revised to "unchanged identities and data", with approval.

The end-to-end Azure verification on 2026-12-08 deployed a generated application through its own workflow to dev and to reviewer-gated prod, then tore both down.

A redeploy to dev on 2026-12-17, after `teardown.cs` had deleted the environment, reused the workstation's `~/.aspire/deployments/<hash>/dev.json` and `dev.json.migration`. Each provisioning step finished in about 0.1 s, and the deploy failed at `login-to-acr-aca-env-acr` because the registry name didn't resolve. With the files moved aside it provisioned again. The registry login then failed once more on the resolver's cached miss, and the next run succeeded. On that machine (AppHost packages 17.0.1) the folder name was the SHA-256 of the lower-cased full `.csproj` path. Aspire's current source derives the name differently for project and single-file AppHosts and falls back to a legacy folder, so the name isn't a stable contract. The state file uses flattened keys (`Azure:ResourceGroup`). The sidecar keeps the state nested, as a serialized JSON string under `CurrentState`. Sources: [deployment state caching](https://aspire.dev/deployment/deployment-state-caching/), [`aspire destroy`](https://aspire.dev/reference/cli/commands/aspire-destroy/) and `FileDeploymentStateManager` in [microsoft/aspire](https://github.com/microsoft/aspire).

The spike code was in `spikes/S01-stateless-deploy` and `.github/workflows/spike-01-deploy.yml` up to commit `2129602`.
