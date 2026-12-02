# S03 — Deploy identity: managed identity + OIDC + constrained RBAC

- **Date**: 2026-12-02
- **Outcome**: pass
- **Versions**: GitHub.com, `azure/login` v3.1.0, Azure CLI on `ubuntu-latest`, Microsoft Graph v1.0. Aspire CLI 17.0.0 for the S01 deploy reused as evidence.

## What was tested

[Bootstrap.ps1](../../../spikes/S03-deploy-identity/Bootstrap.ps1) creates `rg-spike-03` with a user-assigned managed identity. Its federated credential uses the repository's exact environment subject. It grants Contributor and Role Based Access Control Administrator on the resource group, limiting the latter by condition to assigning and deleting AcrPull only. Signed in as a Global Administrator, the bootstrap also assigns the Graph `Application.ReadWrite.OwnedBy` app role to the identity's service principal. It also creates a `spike-03-foreign` app registration that the identity does not own.

The [manual workflow](../../../.github/workflows/spike-03-identity.yml) logs in through OIDC and runs [verify.sh](../../../spikes/S03-deploy-identity/verify.sh) as the deploy identity.

## Evidence

- **Item 1 (OIDC + `aspire deploy`)**: S01 used the same identity shape: an exact immutable subject, Contributor, and RBAC Administrator limited to AcrPull. `aspire deploy --non-interactive` succeeded from fresh runners for both dev and prod (see [S01](S01-stateless-deploy.md)). S03 OIDC login used `repo:MarcelMichau@7761114/boring-dotnet-starter@1480367466:environment:spike-03`.
- **Item 2 (conditioned RBAC)**: S01's deploy succeeded with AcrPull as the only assignable role. Aspire 17 creates the AcrPull grant for the app identity. SQL access uses the Entra admin property, not Azure RBAC. In [run 46843731888](https://github.com/MarcelMichau/boring-dotnet-starter/actions/runs/46843731888) the identity could assign AcrPull and delete that assignment. Assigning Owner returned `AuthorizationFailed`, as did assigning RBAC Administrator to itself.
- **Item 3 (Graph `Application.ReadWrite.OwnedBy`)**: `POST /servicePrincipals/{id}/appRoleAssignments` assigned the role to the managed identity's service principal. The CI token's `roles` claim was `["Application.ReadWrite.OwnedBy"]`. As the identity, the run did the following:
  - created an application (201) and became its owner automatically;
  - created its service principal (201);
  - patched `identifierUris` to `api://{appId}` and added a delegated scope (204);
  - got 403 when patching the foreign app;
  - deleted its own service principal and application (204).
- **Entra replication lag** showed up in both runs:
  - Run [46843447073](https://github.com/MarcelMichau/boring-dotnet-starter/actions/runs/46843447073), attempt 2: `POST /servicePrincipals` returned 403 "Request principal is not the owner" once and succeeded 10s later. The owners read and the service principal delete hit replicas without the object.
  - Run 46843731888: `GET /applications/{id}/owners` returned 404 once, and then everything succeeded. A [Microsoft Q&A thread](https://learn.microsoft.com/en-us/answers/questions/5867457/how-to-resolve-403-errors-in-graph-api-post-v1-0-s) from 2026 reports the same pattern.
- **Azure RBAC propagation**: the first dispatch ran about 30s after the bootstrap. OIDC token exchange succeeded, but `azure/login` failed with "No subscriptions found" because the new role assignments weren't visible yet. A rerun about 2 minutes later succeeded.

## Surprises / differences from the design docs

- The az CLI default tenant can differ from the subscription's tenant. Graph calls in the bootstrap must request a token for the subscription's tenant explicitly. Otherwise the app role is granted in the wrong directory.
- The RBAC condition contains a fixed list of role definition IDs. If the AppHost later grants a new role, for example Service Bus Data Sender, `aspire deploy` fails with `AuthorizationFailed` until the bootstrap is rerun with the new list.
- Entra eventual consistency affects any Graph write sequence under `OwnedBy`. This is relevant to S04: the Graph Bicep extension creates the application and then its service principal.

## Proposed design changes (needs user approval)

1. The `bootstrap.cs` design should derive the condition's role list from the AppHost. It would read the role definition IDs from `aspire publish` output and the script would be rerun when that set changes. The deploy workflow should fail early with a clear message when the published set exceeds the conditioned set.
2. `bootstrap.cs` should wait until the new role assignments are visible to the identity before reporting that the environment is ready, or document a short wait before the first deploy.
3. `bootstrap.cs` should resolve the tenant from the subscription and use it for Graph, not the CLI default tenant.

**Approved (2026-12-02)** and applied to the bootstrap section of `design-template.md` and the deploy identity section of `design-environments.md`. None of them changes a settled decision.

## Cleanup done

Torn down after S04, which ran as this identity (see [S04](S04-entra-bicep.md#cleanup-done)):
- deleted `rg-spike-03`, which removed the deploy identity, its federated credential and its Graph app role assignment;
- deleted and purged the `spike-03-foreign` and CI test app registrations from the Entra recycle bin;
- removed `AZURE_CLIENT_ID` from the `spike-03` GitHub environment, which stays available for reruns, like the S01 environments.
