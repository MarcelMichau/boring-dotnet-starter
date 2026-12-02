# S01 — Stateless Aspire deploy from GitHub Actions

- **Date**: 2026-12-02
- **Outcome**: partial. GitHub dispatched the workflow, but Entra rejected the OIDC subject before Aspire deployment.
- **Versions**: .NET SDK 11.0.100, Aspire CLI 17.0.0, GitHub.com

## What was tested

Checked the [environment design](../../design/design-environments.md) against the private spike repository. Built and published the two Aspire models locally, configured separate temporary managed identities and GitHub environments, and dispatched the dev workflow on a GitHub-hosted runner.

## Evidence

- Aspire documents GitHub Actions OIDC via `azure/login` and supports supplying the Azure deployment target and AppHost parameters through environment variables. First deploy, fresh-runner redeploy, separate environment resources and data survival are still untested.
- The GitHub environments list was initially empty. A `PUT` for the temporary `spike-01-prod` environment with a required reviewer returned HTTP 422. GitHub reported that the billing plan must support the required-reviewers protection rule. A subsequent `GET` showed that the environment had been created with an empty protection-rule list and no variables.
- [GitHub's environment documentation](https://docs.github.com/en/actions/how-tos/deploy/configure-and-manage-deployments/manage-environments) lists plan and repository visibility restrictions for required reviewers.
- The spike AppHost and API built on .NET 11. Aspire published separate resource models with dev and prod names, and the prod Bicep compiled locally. The generated SQL database and container registry use Basic SKUs. The generated model configures managed identities for SQL access and image pulls.
- The user approved manual dispatch for this spike with environment-scoped OIDC. The [first dev run](https://github.com/MarcelMichau/boring-dotnet-starter/actions/runs/46836453446) installed Aspire 17 and reached `azure/login`. Entra returned `AADSTS700213`. The token supplied `repo:OWNER@OWNER-ID/REPO@REPO-ID:environment:spike-01-dev`, while the federated credential used the design's name-only subject. The audience and issuer matched. The deploy and data verification steps were skipped.
- The GitHub API confirmed the owner and repository IDs in the token, a creation date of 2026-12-02, and `use_default: true` for subject customization. [GitHub's OIDC reference](https://docs.github.com/en/actions/reference/security/oidc#immutable-subject-claims) documents immutable IDs in the default subject for repositories created after 2026-07-15.

## Surprises / differences from the design docs

The current private spike repository can hold an environment, but GitHub rejected the required-reviewer rule used by the settled production design. The environment exists even though the configuration request returned an error.

The workflow's default GitHub.com subject differs from the literal subject in the CI identity design and S03. Entra matches a standard federated credential's subject exactly. This also affects the template bootstrap and would block S03 on this repository.

## Proposed design changes (needs user approval)

Use the exact repository-specific environment subject when creating each federated credential. Use the immutable format for new GitHub.com repositories and honor the configured subject for existing repositories, including a legacy name-only default where it still applies. Rerun S01 with the immutable subject, then use the same approach in S03 and the template bootstrap.

The user approved manual dispatch for the prod-shaped S01 run. The independent reviewer gate still requires a repository and plan that support required reviewers.

## Cleanup done

Deleted both temporary Azure resource groups and their deploy identities. A subscription query confirmed there were no remaining groups with the `rg-spike-01` prefix. No SQL, registry, or Container Apps resources were deployed. Both GitHub environments remain available for rerun, with the retired Azure client IDs removed. Removed the local Aspire state emitted by the two publish preflights.
