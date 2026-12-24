# Entra app registrations

The AppHost provisions the API registration and, where enabled, the Scalar client. Module declarations supply the [permissions and roles](permissions.md).

## Entra app registrations as Bicep (Microsoft Graph Bicep extension)

```text
Starter.AppHost/
  Infrastructure/
    Identity.cs                       # AddBicepTemplate("entra", ...) + ("entra-preauth", ...) — dev/prod only
    Bicep/
      entra.bicep                     # API application + service principal; docs client (dev only)
      entra-preauth.bicep             # pre-authorises the docs client (dev) and configured clients on the API's scopes
```

- Each template declares the extension inline — `extension 'br:mcr.microsoft.com/bicep/extensions/microsoftgraph/v1.0:1.0.0'` — so it doesn't depend on Aspire finding a `bicepconfig.json` next to the template.
- **Single-file templates with string parameters.** `aspire publish` copies only the template file, not Bicep modules it references, and writes non-string parameters (lists, `JsonNode`, endpoint references) as `''`. `aspire deploy` handles both, but the published Bicep must compile for PSRule ([ADR 0013](../adr/0013-register-entra-applications-as-bicep.md)).
- **API application** (`Microsoft.Graph/applications@v1.0` + `servicePrincipals`), one per environment (`uniqueName: <app>-api-dev` / `-prod`):
  - Delegated scopes (`oauth2PermissionScopes`) and app roles (`appRoles`) **generated from the modules' permission constants**: the AppHost reads every module's `Permissions` description and passes them to the template as a JSON string parameter, which the template reads with `json()`. Adding a permission in code adds it to Entra on the next deploy.
  - **Scope and app role values differ**: Entra rejects an application whose scope and app role share a value (`DuplicateValue`, [ADR 0013](../adr/0013-register-entra-applications-as-bicep.md)). A permission `Orders.Read` yields scope `Orders.Read` and app role `Orders.Read.All`. One shared helper defines that mapping for both the AppHost and `RequirePermission`.
  - **User roles** from each module's `UserRoles` (e.g. `Orders.Auditor`) are added as app roles with `allowedMemberTypes: ['User']`, passed in the same JSON parameter. An architecture test keeps their values apart from every scope and `.All` app role.
  - Scope and app role IDs come from Bicep `guid(uniqueName, kind, value)`, so they stay stable across deploys.
  - Application ID URI `api://<uniqueName>`, `requestedAccessTokenVersion = 2`. The default tenant app management policy blocks App ID URIs without a tenant identifier except for apps receiving v2 tokens ([ADR 0013](../adr/0013-register-entra-applications-as-bicep.md)).
  - Outputs: `tenantId`, `apiClientId`, `audience` (= the API client ID) → `.WithEnvironment("AzureAd__ClientId", entra.GetOutput("apiClientId"))` etc. on the API. Clients request tokens for `api://<uniqueName>/.default`.
- **Docs client** (dev only): public client pre-authorised for every delegated scope. Register the exact SPA redirect URI at the dev API's `/scalar/` path. Use the same canonical URI for Scalar's authorization-code flow so every versioned docs page uses the same callback.
  - The redirect URI is `https://<API container app name>.<environment default domain>/scalar/`. The AppHost passes the Container Apps environment's `AZURE_CONTAINER_APPS_ENVIRONMENT_DEFAULT_DOMAIN` output and the API resource name. Passing `api.GetEndpoint(...)` instead deadlocks `aspire deploy`: the template waits for the API's endpoint while the API waits for the template's outputs ([ADR 0013](../adr/0013-register-entra-applications-as-bicep.md)).
  - Pre-authorisation is a second template, `entra-preauth.bicep`, which takes the scopes from `entra`'s outputs. It also pre-authorizes the clients in the AppHost's `Entra:Environments:<Dev|Prod>:PreAuthorizedClients` configuration (`{ AppId, Scopes }` per entry, in the AppHost's `appsettings.json`), each for its own scopes, so a UI client doesn't receive the audit scope. The AppHost rejects an entry whose app ID isn't a GUID or whose scopes aren't module permissions. The template runs whenever there's a docs client or a configured client, prod included. Graph rejects pre-authorising a scope in the same request that adds it. The second template repeats the `api` block, because Graph replaces it as a whole.
- **Entra replication lag on first creation**: creating a service principal right after its new application can fail with `Authorization_RequestDenied` under `Application.ReadWrite.OwnedBy`, because a replica doesn't yet show the deploy identity as owner. The deploy workflow retries `aspire deploy` once (see [Environments](../concepts/azure.md)); every Entra resource is idempotent by `uniqueName` ([ADR 0012](../adr/0012-deploy-as-a-managed-identity-with-oidc.md), [ADR 0013](../adr/0013-register-entra-applications-as-bicep.md)).
- **No client secrets anywhere** (the Graph Bicep types don't support password credentials anyway). Services authenticate with managed identities.
- **Deploying identity** (the per-environment user-assigned managed identity used by GitHub Actions via OIDC — see [Environments](../concepts/azure.md)) needs the Microsoft Graph application permission `Application.ReadWrite.OwnedBy` with admin consent — a one-time step per tenant, done by `scripts/bootstrap.cs`. It then owns, and can only manage, the apps it creates.
- **Not automated (on purpose)**: assigning app roles to other services' identities (`appRoleAssignedTo` requires a much broader Graph permission). Callers' role assignments, including assigning users to user roles, are a documented admin step (portal or `az rest`, in the generated solution's README, "Azure"). Consequently the smoke test does not call protected endpoints (see environments doc).
- Removing an app or permission from the template does not delete it from Entra (deployments are incremental). Resource group deletion and `aspire destroy` leave app registrations behind; `scripts/teardown.cs` deletes and purges them by `uniqueName`.
