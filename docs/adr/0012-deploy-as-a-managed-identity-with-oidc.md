# 0012. Deploy as a managed identity with OIDC and conditioned RBAC

- **Status:** Accepted
- **Date:** 2026-12-02
- **Related:** [Environments: deploy identity](../reference/deployment.md#identity--access), [Template: bootstrap](../reference/scripts.md#bootstrapcs--what-it-does-per-environment), [ADR 0003](0003-separate-azure-provisioning-from-runtime-access.md)

## Context

CI needs enough rights to provision an environment, assign roles to the apps' identities and manage Entra app registrations. It must hold no secret and no unconstrained rights to grant access.

## Decision

- Use one user-assigned managed identity per environment. It has a federated credential that matches GitHub's exact environment OIDC subject.
- Grant **Contributor** and **Role Based Access Control Administrator** on the environment's resource group. A condition limits the latter to assigning and deleting the roles the AppHost grants.
- Assign the Graph app role `Application.ReadWrite.OwnedBy`, so the identity can manage only the app registrations it owns.
- `bootstrap.cs` derives the condition's role list from `aspire publish` output. The deploy workflow fails early when the published roles exceed the conditioned set.
- `bootstrap.cs` resolves the tenant from the subscription and uses it for every Azure and Graph token. It waits until the new role assignments are visible before it reports success.

## Alternatives considered

- **An app registration with a federated credential as the deployer.** It is weaker because the registration is another directory object to secure and clean up.
- **Unconditioned User Access Administrator** on the resource group. It works but lets CI grant any role.

## Consequences

- When the AppHost grants a new role, rerun `bootstrap.cs`. Until then, `aspire deploy` fails with `AuthorizationFailed`.
- The Azure CLI's default tenant can differ from the subscription's tenant. Taking the tenant from the CLI would grant the Graph role in the wrong directory.
- Azure RBAC and Entra are eventually consistent. A first login about 30 seconds after bootstrap found no subscriptions. Graph writes under `OwnedBy` occasionally hit a replica that doesn't yet show the identity as owner. See [ADR 0013](0013-register-entra-applications-as-bicep.md) for the deploy retry.

## Evidence

Spike S03 (2026-12-02). The identity signed in over OIDC and deployed (the deploys behind [ADR 0010](0010-deploy-from-ci-without-cached-state.md) used the same shape). It could assign and delete AcrPull. Assigning Owner, or RBAC Administrator to itself, returned `AuthorizationFailed`. With `Application.ReadWrite.OwnedBy`, it created an application and service principal, became the owner automatically, updated and deleted them, and got 403 on an application it didn't own.

The spike code was in `spikes/S03-deploy-identity` and `.github/workflows/spike-03-identity.yml` up to commit `2129602`.
