# API pipeline

Scope: everything between an HTTP request arriving at `Starter.Api` and a module endpoint running: hosting, auth, Entra app registrations, versioning, OpenAPI/Scalar, validation, errors, idempotency, concurrency, rate limiting, timeouts, health, conventions.

## Key decisions
- **No browser callers**: no CORS, no SPA app registration for consumers.
- **Entra app registrations are infrastructure as code**: Bicep modules using the Microsoft Graph Bicep extension (GA since July 2025), added to the AppHost with `AddBicepTemplate`, deployed by `aspire deploy` in dev and prod.
- **Idempotency keys** on create-style `POST` endpoints.
- **Optimistic concurrency** with ETag / `If-Match` on every state change to an existing resource.

## Program.cs shape
`Starter.Api` stays a thin composition root. Cross-cutting setup lives in `Starter.Platform` (hosts only); what endpoints use (permissions, idempotency and `If-Match` filters, problem mappings) lives in `Starter.Modularity`.

```csharp
// ApiHost.cs: services (the tests' WebApplicationFactory builds the same host)
var builder = WebApplication.CreateBuilder(args);

builder.AddExternalSecrets(builder.Environment.IsDevelopment());  // Key Vault references; dev user-secrets store
builder.AddServiceDefaults();     // OpenTelemetry, health checks, resilience, service discovery, App Configuration
builder.AddApiPlatform();         // auth, authz, versioning, OpenAPI, ProblemDetails, validation, JSON,
                                  // feature flags, cache, idempotency store, rate limits, timeouts
builder.Services.AddOutboxMessaging(ModuleCatalog.Messaging);     // outbox writes only; no Service Bus client

foreach (var module in ModuleCatalog.All)   // the one explicit list of modules
{
    module.AddApi(builder);
}

// Program.cs: the pipeline
var app = ApiHost.CreateBuilder(args).Build();

app.UseExceptionHandler();        // unexpected exceptions → 500 ProblemDetails
app.UseStatusCodePages();         // bare 4xx/5xx → ProblemDetails
app.UseAppConfigurationRefresh(); // request-driven refresh of flags and runtime settings (Azure only)
app.UseAuthentication();
app.UseCallerTelemetry();         // enduser.id, caller type and client app on the span and log scope
app.UseAuthorization();
app.UseRateLimiter();             // after auth: partitions by caller identity
app.UseRequestTimeouts();

app.MapHealthEndpoints();         // /health/live, /health/ready — anonymous, no details
app.MapApiDocs();                 // /openapi/v1.json + /scalar/ — only when Api:Docs:Enabled

var api = app.MapApi();           // versioned group /v{version:apiVersion}, requires auth + rate limit
foreach (var module in ModuleCatalog.All)
{
    module.MapApi(api);
}

app.Run();
```

Hosting details:
- Kestrel listens on HTTP 8080 in the container; TLS ends at the Container Apps ingress. No HTTPS redirection or HSTS in the app.
- `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` set by the AppHost.
- No CORS.

## Authentication (Microsoft Entra ID, workforce, single tenant)
- `Microsoft.Identity.Web`: `AddMicrosoftIdentityWebApi(configuration, "AzureAd")`. `AzureAd:TenantId`, `AzureAd:ClientId` and `AzureAd:Audience` come from the app-registration Bicep outputs, wired by the AppHost as environment variables. `AzureAd:Audience` is the API's client ID: v2 access tokens carry the client ID as `aud`, and Identity.Web accepts only the configured audience when one is set ([ADR 0013](../adr/0013-register-entra-applications-as-bicep.md)).
- Two kinds of caller:
  - **Users** (delegated): token carries `scp`, e.g. `Orders.Read`.
  - **Services** (app-only): token carries `roles`, e.g. `Orders.Read.All`.
  - Some endpoints also require a **user role** for delegated callers: an app role assigned to users, carried in `roles` next to `scp`, e.g. `Orders.Auditor`.
- **Authentication hook**: `AddApiPlatform(configureAuthentication)` runs an optional `Action<AuthenticationBuilder>` after the default scheme is registered. A project with a second issuer (for example customers from an External ID tenant next to workforce services) adds its JwtBearer scheme and a policy scheme that forwards by issuer, and sets it as the default; `RequirePermission` policies work unchanged because they don't name a scheme.
- **Local development**: `dotnet user-jwts` mints dev tokens with chosen scopes/roles; `scripts/dev-token.cs` wraps it (`--scope`, `--role`, `--user-role`, `--claim`); the `Development` environment trusts them. No Entra needed to run locally, and the app-registration Bicep is not added to the model when running locally.

## Entra app registrations as Bicep (Microsoft Graph Bicep extension)

```
Starter.AppHost/
  Infrastructure/
    Identity.cs                       # AddBicepTemplate("entra", ...) + ("entra-preauth", ...) — dev/prod only
    Bicep/
      entra.bicep                     # API application + service principal; docs client (dev only)
      entra-preauth.bicep             # dev only: pre-authorises the docs client on the API's scopes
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
- **Entra replication lag on first creation**: creating a service principal right after its new application can fail with `Authorization_RequestDenied` under `Application.ReadWrite.OwnedBy`, because a replica doesn't yet show the deploy identity as owner. The deploy workflow retries `aspire deploy` once (see [Environments](environments.md)); every Entra resource is idempotent by `uniqueName` ([ADR 0012](../adr/0012-deploy-as-a-managed-identity-with-oidc.md), [ADR 0013](../adr/0013-register-entra-applications-as-bicep.md)).
- **No client secrets anywhere** (the Graph Bicep types don't support password credentials anyway). Services authenticate with managed identities.
- **Deploying identity** (the per-environment user-assigned managed identity used by GitHub Actions via OIDC — see [Environments](environments.md)) needs the Microsoft Graph application permission `Application.ReadWrite.OwnedBy` with admin consent — a one-time step per tenant, done by `scripts/bootstrap.cs`. It then owns, and can only manage, the apps it creates.
- **Not automated (on purpose)**: assigning app roles to other services' identities (`appRoleAssignedTo` requires a much broader Graph permission). Callers' role assignments, including assigning users to user roles, are a documented admin step (portal or `az rest`, in the generated solution's README, "Azure"). Consequently the smoke test does not call protected endpoints (see environments doc).
- Removing an app or permission from the template does not delete it from Entra (deployments are incremental). Resource group deletion and `aspire destroy` leave app registrations behind; `scripts/teardown.cs` deletes and purges them by `uniqueName`.

## Authorization
- **Fallback policy = authenticated caller**; only health endpoints opt out.
- **Every endpoint declares a permission**: `.RequirePermission(OrdersPermissions.Write)`, satisfied by the matching scope `Orders.Write` (users) or app role `Orders.Write.All` (services).
- **One explicit policy per endpoint**: `RequirePermission` attaches a policy built from `RequireAuthenticatedUser()`, Identity.Web's `ScopeOrAppPermissionAuthorizationRequirement` and, if a user role is given, `UserRoleRequirement`. It doesn't rely on `DefaultPolicy` (which Identity.Web's endpoint metadata needs), so replacing the default policy, for example for a second issuer, can't drop the check. A regression test replaces it and runs the authorization matrix.
- **User roles**: `.RequirePermission(OrdersPermissions.AuditRead, OrdersRoles.Auditor)`. Delegated callers (a token with `scp`, the same test as `TokenActor`) need the scope and the role; app-only callers still need only the `.All` app role. There's no role requirement without a permission. Gap filled: Identity.Web has no "scope and role" requirement for delegated callers, so `UserRoleRequirement` is ours.
- **Delegated-only endpoints**: `.RequirePermission(SurveysPermissions.Write, delegatedOnly: true)` admits only users with the scope (and the role, if one is given); a service gets an authorization 403 even with the `.All` app role, because the policy's `ScopeOrAppPermissionAuthorizationRequirement` lists no app permissions. The flag is on `RequiredPermissionMetadata`, so the authorization matrix expects services to be refused and the operation description says users only. Entra still registers the permission's app role (it comes from the module's permission list, not its endpoints); assigning it grants nothing on delegated-only endpoints.
- Each module owns its permission and role constants, which also feed the Entra Bicep (above); roles are listed in `IModule.UserRoles`.
- **Audit endpoints require the module's `Auditor` user role**: tenant-wide admin consent (for the docs client, or any client) grants a delegated scope to every user, so the scope alone doesn't limit who reads the audit trail.
- The OpenAPI operation description names a required user role and says when an endpoint is for users only; OAuth security requirements can't express app roles.
- **Architecture tests** (rules 8, 12 and 12a in [Testing](testing.md#layer-4--architecture-tests-starterarchitecturetests-archunitnet)): every mapped endpoint except health has a permission requirement; every user role an endpoint requires is declared by its module, is named `<Module>.<Name>` and differs from every scope and `.All` app role; every audit endpoint requires a user role.
- Resource-level checks happen in the handler and return a union case (`ForbiddenError` → 403).

## Versioning (Asp.Versioning 10.x)
- Packages: `Asp.Versioning.Http` and `Asp.Versioning.Mvc.ApiExplorer`. The released `Asp.Versioning.OpenApi` 10.x depends on OpenAPI.NET 2.x and cannot restore with ASP.NET Core 11's OpenAPI.NET 3.x dependency.
- URL segment `/v{version:apiVersion}/…`; one API-wide version set; `ReportApiVersions`.
- Policy: additive changes stay in the current version; a breaking change adds only that endpoint under `v2`; unchanged endpoints map to both; the old version is deprecated with a Sunset header; at most two live versions.

## OpenAPI & Scalar
- `Microsoft.AspNetCore.OpenApi` uses `AddOpenApiCore()` and an `IAdditionalOpenApiDocumentNameResolver` that reads version groups from Asp.Versioning's `IApiVersionDescriptionProvider`. Runtime and build-time generation use the same document names, one per API version.
- Use .NET 11's **OpenAPI 3.2** default. Scalar renders it and completes the authorization-code flow with PKCE ([ADR 0018](../adr/0018-generate-versioned-openapi-with-aspnet-core.md)).
- Transformers add: OAuth2 security scheme (Entra auth code + PKCE), per-operation security from the endpoint's permission, ProblemDetails responses for documented errors, `Idempotency-Key` / `If-Match` headers where required.
- **Build-time generation** (`Microsoft.Extensions.ApiDescription.Server`) writes `openapi/v1.json` into the repo; CI fails if it differs from the committed file.
- **Scalar** and `/openapi` are mapped only when `Api:Docs:Enabled` (local + dev on, prod off). In dev, Scalar signs in via the docs client with PKCE `S256` and the configured `/scalar/` callback. The authority defaults to `AzureAd:Instance` plus `AzureAd:TenantId`; `Api:Docs:OAuth:Authority` (an absolute `https` URL such as `https://contoso.ciamlogin.com/<tenant-id>`) overrides it for a docs client in another tenant.

## Validation
- Built-in minimal API validation (`AddValidation()`, Microsoft.Extensions.Validation): DataAnnotations, `IValidatableObject`, .NET 11 async validators only where I/O is truly needed.
- Shape → 400 (validation). Business rules → domain union → 409/422. Uniqueness → database constraint.

## Idempotency (create-style POST)
- Endpoints opt in with `.RequireIdempotencyKey()`; the template applies it to every create endpoint (e.g. `POST /v1/orders`). Header: `Idempotency-Key` (client-generated, e.g. a UUID).
- Store: `platform.IdempotencyRecords` (small DbContext owned by `Starter.Platform`, behind the `IIdempotencyStore` the filter in `Starter.Modularity` uses; infrastructure, not business data), PK `(CallerId, Key)`, with request hash, status, response status/body/headers, `ExpiresAt` (24h).
- Flow (endpoint filter):
  | Situation | Result |
  |---|---|
  | Header missing on an idempotent endpoint | 400 |
  | New key | Record `InProgress` (60s lease, `IdempotencyEndpoints.Lease`, public so a handler can keep its own deadline inside it) → run handler → store response, `Completed` |
  | Same key, same request, `Completed` | Replay stored response (same status, body, `Location`, `ETag`) + `Idempotency-Replayed: true` header |
  | Same key, different request body | 422 (`code: idempotency.key-reused`) |
  | Same key, still `InProgress` | 409 (`code: idempotency.in-progress`), `Retry-After: 1` |
  | Handler returns 5xx / throws | Record deleted, so the client can retry |
- Known gap: a crash after the business commit but before the response is stored lets an expired lease re-run the request. Accepted: the window is milliseconds, and create handlers can additionally use natural keys.
- Housekeeping job deletes expired records.

## Optimistic concurrency (ETag / If-Match)
- Aggregates carry a SQL `rowversion` mapped as the EF Core concurrency token.
- `GET` of a single resource returns `ETag: "<rowversion, base64>"`; every successful state change returns the new ETag.
- **Every state change to an existing resource** (`PUT`, `PATCH`, `DELETE`, and action endpoints like `POST /v1/orders/{id}/cancel`) declares `.RequireIfMatch()`:
  - Missing `If-Match` → 428 Precondition Required.
  - The handler applies the client's version as the original concurrency value; `DbUpdateConcurrencyException` → `PreconditionFailedError` union case → 412.
- Architecture test (rule 10): every non-GET endpoint with a route parameter named `id` (any case) or ending in `Id` declares `.RequireIfMatch()`. So nested commands such as `POST /quotes/{id}/lines`, which change the existing aggregate, need the parent's ETag; an `Idempotency-Key` can't replace it.

## Errors (ProblemDetails everywhere)
| Status | Source |
|---|---|
| 400 | Validation failure, malformed JSON, missing `Idempotency-Key` |
| 401 / 403 | Authentication / authorization (incl. `ForbiddenError`) |
| 404 | `NotFoundError` |
| 409 | `ConflictError`, idempotent request in progress |
| 412 | `PreconditionFailedError` (stale ETag) |
| 422 | `RuleBrokenError`, idempotency key reused with a different request |
| 428 | Missing `If-Match` |
| 429 | Rate limit, with `Retry-After` |
| 500 | Unexpected exception — no internals in the response |
| 503 | `UnavailableError` for an expected temporary outage, with optional positive `Retry-After` in whole seconds. Release any idempotency claim. |
| 504 | Request timeout |

- Every ProblemDetails carries `traceId` and, for known errors, a stable `code` (e.g. `orders.already-shipped`).

## JSON
- System.Text.Json, camelCase, enums as strings (each module's source-generated context sets `UseStringEnumConverter`), strict number handling (`JsonNumberHandling.Strict`: numbers aren't read from strings, and OpenAPI types them as `integer`/`number` rather than `integer | string`), source-generated contexts per module chained via `TypeInfoResolverChain`.
- DTO records per feature; domain types never serialised. Unknown request properties ignored.

## Rate limiting & timeouts
- Built-in rate limiter: token bucket per caller object ID (`oid`), limits from configuration, in-memory per replica (abuse guard, not quota).
- Built-in request timeouts: default 30s, per-endpoint override; cancellation flows into EF Core.

## Health
- `/health/live` (process only), `/health/ready` (SQL). Anonymous, no details, mapped in every environment (Aspire's default maps them in Development only). Wired to Container Apps probes by the AppHost.

## Conventions for module endpoints
- Pagination: cursor-based `?limit=50&cursor=…` → `{ items, nextCursor }`, max 100.
- Create → 201 + `Location` + `ETag`; async-accepted work → 202 + status URL.
- `HybridCache` explicitly in handlers where useful; no output caching. It runs in memory per replica; a Redis L2 is added when a module needs a cache shared across replicas (README, "Caching"), not by default (nothing used it, and Azure Managed Redis is a paid resource in both environments).
- `TypedResults` everywhere; `.ProducesProblem(...)` for union error cases.


## Related decisions

- [ADR 0004: Compose API authorization and documentation from modules](../adr/0004-compose-api-authorization-and-documentation-from-modules.md)
- [ADR 0006: Preserve audit history and request semantics](../adr/0006-preserve-audit-history-and-request-semantics.md)
- [ADR 0013: Register Entra applications as Bicep templates in the AppHost](../adr/0013-register-entra-applications-as-bicep.md)
- [ADR 0018: Generate versioned OpenAPI 3.2 documents with ASP.NET Core and Scalar](../adr/0018-generate-versioned-openapi-with-aspnet-core.md)
