# Identity and access

Local development tokens and Microsoft Entra tokens carry the permissions that module endpoints check. A user delegates access through scopes. A service receives app roles.

See [permissions and roles](../reference/permissions.md) for the access checks and [Entra registrations](../reference/entra.md) for the resources deployed in each environment.

## Authentication (Microsoft Entra ID, workforce, single tenant)

- `Microsoft.Identity.Web`: `AddMicrosoftIdentityWebApi(configuration, "AzureAd")`. `AzureAd:TenantId`, `AzureAd:ClientId` and `AzureAd:Audience` come from the app-registration Bicep outputs, wired by the AppHost as environment variables. `AzureAd:Audience` is the API's client ID: v2 access tokens carry the client ID as `aud`, and Identity.Web accepts only the configured audience when one is set ([ADR 0013](../adr/0013-register-entra-applications-as-bicep.md)).
- Two kinds of caller:
  - **Users** (delegated): token carries `scp`, e.g. `Orders.Read`.
  - **Services** (app-only): token carries `roles`, e.g. `Orders.Read.All`.
  - Some endpoints also require a **user role** for delegated callers: an app role assigned to users, carried in `roles` next to `scp`, e.g. `Orders.Auditor`.
- **Authentication hook**: `AddApiPlatform(configureAuthentication)` runs an optional `Action<AuthenticationBuilder>` after the default scheme is registered. A project with a second issuer (for example customers from an External ID tenant next to workforce services) adds its JwtBearer scheme and a policy scheme that forwards by issuer, and sets it as the default; `RequirePermission` policies work unchanged because they don't name a scheme.
- **Local development**: `dotnet user-jwts` mints dev tokens with chosen scopes/roles; `scripts/dev-token.cs` wraps it (`--scope`, `--role`, `--user-role`, `--claim`); the `Development` environment trusts them. No Entra needed to run locally, and the app-registration Bicep is not added to the model when running locally.
