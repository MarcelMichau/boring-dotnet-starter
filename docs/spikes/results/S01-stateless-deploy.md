# S01 — Stateless Aspire deploy from GitHub Actions

- **Date**: 2026-12-02
- **Outcome**: pass against the revised criterion (user-approved 2026-12-02). Stateless deploy, OIDC login, environment isolation, and resource and data preservation passed. The fresh-runner redeploy reapplied the ARM templates, which the original no-reprovisioning wording did not allow.
- **Versions**: .NET SDK 11.0.100, Aspire CLI 17.0.0, GitHub.com

## What was tested

Checked the [environment design](../../design/design-environments.md) against the private spike repository. Built and published the two Aspire models locally. [Bootstrap.ps1](../../../spikes/S01-stateless-deploy/Bootstrap.ps1) sets up each resource group, managed identity and GitHub environment. The [manual workflow](../../../.github/workflows/spike-01-deploy.yml) accepts a profile and an optional seed run ID for the read-only redeploy probe.

## Evidence

- Aspire documents GitHub Actions OIDC via `azure/login` and supports supplying the Azure deployment target and AppHost parameters through environment variables.
- The GitHub environments list was initially empty. A `PUT` for the temporary `spike-01-prod` environment with a required reviewer returned HTTP 422. GitHub reported that the billing plan must support the required-reviewers protection rule. A subsequent `GET` showed that the environment had been created with an empty protection-rule list and no variables.
- [GitHub's environment documentation](https://docs.github.com/en/actions/how-tos/deploy/configure-and-manage-deployments/manage-environments) lists plan and repository visibility restrictions for required reviewers.
- The spike AppHost and API built on .NET 11. Aspire published separate resource models with dev and prod names, and the prod Bicep compiled locally. The generated SQL database and container registry use Basic SKUs. The generated model configures managed identities for SQL access and image pulls.
- The user approved manual dispatch for this spike with environment-scoped OIDC. The [first dev run](https://github.com/MarcelMichau/boring-dotnet-starter/actions/runs/46836453446) installed Aspire 17 and reached `azure/login`. Entra returned `AADSTS700213`. The token supplied `repo:OWNER@OWNER-ID/REPO@REPO-ID:environment:spike-01-dev`, while the federated credential used the design's name-only subject. The audience and issuer matched. The deploy and data verification steps were skipped.
- The GitHub API confirmed the owner and repository IDs in the token, a creation date of 2026-12-02, and `use_default: true` for subject customization. [GitHub's OIDC reference](https://docs.github.com/en/actions/reference/security/oidc#immutable-subject-claims) documents immutable IDs in the default subject for repositories created after 2026-07-15.
- After the exact subject was configured, both runners passed OIDC. Azure then rejected the generated SQL database with `ProvisioningDisabled`. The Basic SKU override had left Aspire's default `useFreeLimit` setting in the Bicep. Calling `WithDefaultAzureSku()` before applying the explicit Basic override removed the incompatible offer settings.
- The corrected [dev seed](https://github.com/MarcelMichau/boring-dotnet-starter/actions/runs/46837847529) and [prod seed](https://github.com/MarcelMichau/boring-dotnet-starter/actions/runs/46837847558) ran commit `4784fff` from fresh GitHub-hosted runners. Both asserted that `~/.aspire/deployments` was absent. `aspire deploy --non-interactive` completed using Azure CLI credentials from OIDC and environment variables for all target settings and the marker parameter. The two successful seeds reused infrastructure from the SQL-failed attempts and created the SQL databases and APIs.
- The app and SQL resources were separate in `rg-spike-01` and `rg-spike-01-prod`. The HTTP responses reported the AppHost environment and independent seed markers `46837847529` and `46837847558`. Both S01 APIs used external HTTPS ingress so the GitHub-hosted runner could read the marker. Production network topology is tested in S02.
- The [dev redeploy](https://github.com/MarcelMichau/boring-dotnet-starter/actions/runs/46839475949) used the same commit on a third fresh runner. It ran without prompts and returned the original dev marker `46837847529` with `configuredMarker: "verify"`, which disabled schema creation and seeding. The database creation timestamp remained `2026-12-02T08:09:44.503Z`, and all 13 listed Azure resource IDs matched across the two dev runs.
- Azure recorded new deployments for the existing dev SQL server, registry, identities, Container Apps environment, SQL grant script and API. The resource ID comparison and original SQL marker established resource reuse and data survival, while the new deployment records show that a fresh runner still reapplies infrastructure.

## Surprises / differences from the design docs

The current private spike repository can hold an environment, but GitHub rejected the required-reviewer rule used by the settled production design. The environment exists even though the configuration request returned an error.

The workflow's default GitHub.com subject differs from the literal subject in the CI identity design and S03. Entra matches a standard federated credential's subject exactly. This also affects the template bootstrap and would block S03 on this repository.

Aspire 17 can deploy without restoring local state, and ARM reapplies the resource definitions on the next run. S01's original wording combined skipping infra provisioning with preserving the resources and data. The latter passed.

## Proposed design changes (needs user approval)

The user approved an exact repository-specific environment subject for each federated credential. The template bootstrap design accounts for existing repositories, and the S01 bootstrap uses the immutable default subject for this repository.

**Approved (2026-12-02)**: keep cache-free deployment and revise the repeat-deploy acceptance criterion to require unchanged resource identities and data, while allowing ARM to reapply the infrastructure. The spike plan's S01 criterion 2 was updated to match.

The user approved manual dispatch for the prod-shaped S01 run. The independent reviewer gate still requires a repository and plan that support required reviewers.

## Cleanup done

Both temporary resource groups were deleted after the tests. The apps, databases, registries, workspaces and identities were removed first. The two Container Apps environments entered `ScheduledForDelete` with no customer-managed subnet. The nested Aspire Dashboard components were deleted, then Azure accepted direct retries for the environment deletions. A subscription query at 08:46 UTC confirmed that neither `rg-spike-01` nor `rg-spike-01-prod` remains. Both GitHub environments remain available for rerun with the retired Azure client IDs removed. The local Aspire state created by the publish preflights was removed.
