# S01 — Stateless Aspire deploy from GitHub Actions

- **Date**: 2026-12-02
- **Outcome**: partial. The GitHub reviewer gate was unavailable. The user approved manual dispatch for this spike, and Azure deployment is pending.
- **Versions**: .NET SDK 11.0.100, Aspire CLI 17.0.0, GitHub.com

## What was tested

Checked the [environment design](../../design/design-environments.md) against the private spike repository before creating Azure resources. Reviewed current [Aspire deploy documentation](https://aspire.dev/deployment/azure/) and verified that the Azure CLI could list SQL editions in South Africa North.

## Evidence

- Aspire documents GitHub Actions OIDC via `azure/login` and supports supplying the Azure deployment target and AppHost parameters through environment variables. First deploy, fresh-runner redeploy, separate environment resources and data survival are still untested.
- The GitHub environments list was initially empty. A `PUT` for the temporary `spike-01-prod` environment with a required reviewer returned HTTP 422. GitHub reported that the billing plan must support the required-reviewers protection rule. A subsequent `GET` showed that the environment had been created with an empty protection-rule list and no variables.
- [GitHub's environment documentation](https://docs.github.com/en/actions/how-tos/deploy/configure-and-manage-deployments/manage-environments) lists plan and repository visibility restrictions for required reviewers.
- The spike AppHost and API built on .NET 11. Aspire published separate resource models with dev and prod names, and the prod Bicep compiled locally. The generated SQL database and container registry use Basic SKUs. The application connects to SQL and pulls its image with managed identities.

## Surprises / differences from the design docs

The current private spike repository can hold an environment, but GitHub rejected the required-reviewer rule used by the settled production design. The environment exists even though the configuration request returned an error.

## Proposed design changes (needs user approval)

For S01 on this repository, use a manually dispatched workflow for the prod-shaped spike and keep environment-scoped OIDC. That tests deployment and redeployment but provides no independent reviewer gate. Verify the actual gate on a repository and plan that support required reviewers. If the starter must enforce manual approval on private repositories under the current plan, decide on an alternative approval mechanism before changing the production design.

## Cleanup done

The repository remains private. The empty `spike-01-prod` GitHub environment remains available for a later run. No Azure resources were created. The subscription returned no resource groups with the `rg-spike-01` prefix.
