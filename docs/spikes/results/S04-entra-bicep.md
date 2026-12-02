# S04 — Entra app registrations as Bicep under `aspire deploy`

- **Date**: 2026-12-02
- **Outcome**: pass with workarounds. All six items work, but four of them needed changes to the design's shape (see proposals).
- **Versions**: Aspire CLI and hosting 17.0.0, .NET SDK 11.0.100, Microsoft Graph Bicep extension `microsoftgraph/v1.0:1.0.0` (latest GA tag on MCR; `1.1.0-preview` also exists), Microsoft.Identity.Web 4.18.0.

## What was tested

The [AppHost](../../../spikes/S04-entra-bicep/AppHost/Program.cs) adds a Container Apps environment, one API and the Entra template with `AddBicepTemplate`. [entra.bicep](../../../spikes/S04-entra-bicep/AppHost/Bicep/entra.bicep) declares the Graph extension inline and calls three modules: API app + service principal, docs client + service principal, and a second pass that pre-authorises the docs client. The AppHost passes a C# permission list. `SpikeExtraPermission` simulates adding a permission in code. The API runs Microsoft.Identity.Web with the template outputs.

The [workflow](../../../.github/workflows/spike-04-entra.yml) runs as the S03 deploy identity (`Application.ReadWrite.OwnedBy` only) in `rg-spike-03`. It deploys dev and runs [verify.sh](../../../spikes/S04-entra-bicep/verify.sh).

## Evidence

The final redeploy, [run 46854513261](https://github.com/MarcelMichau/boring-dotnet-starter/actions/runs/46854513261), passed every check.

| Item | Result | Evidence |
| --- | --- | --- |
| 1. Inline extension, no `bicepconfig.json` | Pass | `aspire deploy` compiled and deployed `entra.bicep` and its three modules. |
| 2. Create, then update on redeploy, as the S03 identity | Pass with fixes | The identity created both apps and service principals. A redeploy with `orders.cancel` added the scope and app role. Existing scope and role IDs were unchanged because the Bicep derives them with `guid()`. |
| 3. Scopes and app roles from a C# list | Pass | `WithParameter("permissions", List<string>)` (the `IEnumerable<string>` overload) reached the template. The `JsonNode` overload also compiles. |
| 4. `api://<uniqueName>` identifier URI | Pass | The tenant's Microsoft-set `uriAdditionWithoutUniqueTenantIdentifier` restriction is on. It exempts apps receiving v2 tokens, and the template sets `requestedAccessTokenVersion: 2`. |
| 5. Outputs flow into the API | Pass with fix | `tenantId`, `apiClientId`, `audience` and `docsClientId` reached the container app's environment. A token for `api://spike-04-api-dev` was accepted (200) and an anonymous call got 401. |
| 6. Dev-only docs client, redirect from the API endpoint, no cycle | Pass with workaround | The SPA redirect was exactly `https://s04-dev-api.<domain>/scalar/`, and the client was pre-authorised for all API scopes. The interactive Scalar sign-in in a browser wasn't exercised. |

### Problems found, in the order they appeared

1. **Endpoint reference deadlock** ([run 46846156504](https://github.com/MarcelMichau/boring-dotnet-starter/actions/runs/46846156504), cancelled after 19 minutes). The API took `entra` outputs and `entra` took `api.GetEndpoint("http")`. Aspire started `provision-entra` immediately, but it never created an ARM deployment and the pipeline hung with no error or timeout. Passing the environment's `AZURE_CONTAINER_APPS_ENVIRONMENT_DEFAULT_DOMAIN` output plus the app name fixed it. Container Apps serves an external app at `https://<app name>.<default domain>`, and Aspire names the container app after the resource. [Aspire issue #11701](https://github.com/microsoft/aspire/issues/11701) reports related endpoint-reference trouble with Container Apps.
2. **Entra replication lag on first creation**, in [run 46849597456](https://github.com/MarcelMichau/boring-dotnet-starter/actions/runs/46849597456) and [run 46850990090](https://github.com/MarcelMichau/boring-dotnet-starter/actions/runs/46850990090). Each new app's service principal failed with `Authorization_RequestDenied: … the backing application of the service principal being created must in the local tenant`. The application succeeded, but the service principal create hit a replica that didn't yet show the identity as owner, which is the S03 pattern. The extension doesn't retry. Rerunning the job got the deploy past it both times, because `uniqueName` makes the application idempotent.
3. **Scope and app role can't share a value.** The API app failed with `DuplicateValue`. A direct Graph probe confirmed it: an app with scope `orders.read` and app role `orders.read` returns 400, while different values return 201. The spike gives roles a `.all` suffix.
4. **A scope can't be pre-authorised in the request that adds it.** Redeploying with `orders.cancel` failed with `InvalidValue: …delegatedPermissionIds has a Permission Id that cannot be found`. The fix splits the work into two modules: the API module writes the app without `preAuthorizedApplications`, then `api-preauth.bicep` writes the `api` block again with the scopes and pre-authorisation. The second pass left `identifierUris` and `appRoles` intact, so the extension only updates the properties a module declares.
5. **Wrong audience.** With `AzureAd:Audience = api://spike-04-api-dev`, every token got 401 `The audience '(null)' is invalid`. A v2 token's `aud` is the API's client ID, and Microsoft.Identity.Web accepts only the configured `Audience` when one is set ([RegisterValidAudience](https://github.com/AzureAD/microsoft-identity-web/blob/432c6daaf10b979c90016f8bd1eac04c311dfeea/src/Microsoft.Identity.Web/Resource/RegisterValidAudience.cs), [claims validation](https://learn.microsoft.com/en-us/entra/identity-platform/claims-validation)). The `audience` output is now the app ID. Clients still request `api://<uniqueName>/.default`.

## Surprises / differences from the design docs

- **`aspire publish` output can't be trusted for this template:**
  - It writes only `entra.bicep` and not its modules, so the published `main.bicep` doesn't compile (`BCP091`).
  - It writes `''` for the list parameter (both the `IEnumerable<string>` and `JsonNode` overloads) and for a direct `EndpointReference`.
  - `aspire deploy` passed the real values and found the modules, so only published artifacts are affected. That matters for PSRule over publish output (S14) and for reviewing generated Bicep.
- **Deleting the resource group doesn't remove Graph resources.** App registrations survive `aspire destroy` and resource group deletion. A deleted app stays in the recycle bin for 30 days unless purged, which may block reusing its `uniqueName`.
- The design's "outputs `audience`" and "scopes and app roles from the same permission constants" can't be used as written (problems 3 and 5).

## Proposed design changes (needs user approval)

**All seven approved (2026-12-02)** and applied to `design-api-pipeline.md`, `design-environments.md`, `design-template.md`, `design-testing.md` and `decisions.md`. For 1, the roles use `.All`, matching the casing already in the authentication section. For 7, the single-file option was taken: the docs client moved into `entra.bicep`, and the pre-authorisation pass became its own template, `entra-preauth.bicep`, because one deployment can't declare the same app twice.

1. **App role values differ from scope values.** Entra rejects shared values, which conflicts with "every endpoint declares a permission, satisfied by the matching scope or app role" in `design-api-pipeline.md`. Proposal: each permission constant yields scope `orders.write` and app role `orders.write.all`, and `RequirePermission` accepts either. The mapping lives in one place, shared by the AppHost (Bicep parameter) and the API (authorization).
2. **The `audience` output is the API client ID.** The App ID URI is still `api://<uniqueName>` and is what clients request.
3. **Build the docs redirect from the Container Apps environment's default domain, not `api.GetEndpoint(...)`.** An `EndpointReference` deadlocks `aspire deploy`.
4. **Pre-authorise in a second module** (`api-preauth.bicep`), after the API app's scopes exist.
5. **Make the first Entra deploy survive replication lag.** The deploy workflow retries `aspire deploy` once after a short wait when it fails. It's cheap and safe because every resource is idempotent, and only the first creation of each app is affected. The alternative, creating apps in `bootstrap.cs`, gives up infrastructure as code.
6. **`teardown.cs` deletes and purges the environment's app registrations by `uniqueName`.** `aspire destroy` and resource group deletion leave them behind.
7. **For publish fidelity (S14), keep `entra.bicep` a single file and pass permissions as a JSON string** that the template reads with `json()`. Otherwise, accept that published Entra Bicep is incomplete and point PSRule at the deploy-time model. To confirm in S14.

## Cleanup done

- Deleted and purged from the Entra recycle bin:
  - the S04 API and docs app registrations, which also removed their service principals;
  - the S03 `spike-03-foreign` app;
  - the S03 and S04 probe apps.
- Removed `AZURE_CLIENT_ID` from the `spike-03` GitHub environment.
- Deleted `rg-spike-03`, which removed the deploy identity, its federated credential and its Graph app role assignment. As in S01, the Container Apps environment sat in `ScheduledForDelete` until the Aspire Dashboard component was removed and the environment deletion was retried directly. A subscription query at 10:20 UTC confirmed that no `rg-spike-*` group remains.
