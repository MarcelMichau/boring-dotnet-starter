# API request lifecycle

Follow a request from the API host to the module endpoint. Authentication establishes the caller before authorisation and rate limiting. A successful write can record an event without contacting Service Bus.

See [identity and access](identity.md), [permissions and roles](../reference/permissions.md) and [API conventions](../reference/api.md).

```mermaid Authentication precedes authorisation, rate limits, timeouts and the module endpoint.
flowchart TD
    A[Request] --> B[Authenticate caller]
    B --> C[Record caller telemetry]
    C --> D[Check permissions]
    D --> E[Apply limits and timeouts]
    E --> F[Module endpoint]
```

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

## Related decisions

- [ADR 0004: Compose API authorization and documentation from modules](../adr/0004-compose-api-authorization-and-documentation-from-modules.md)
- [ADR 0006: Preserve audit history and request semantics](../adr/0006-preserve-audit-history-and-request-semantics.md)
- [ADR 0013: Register Entra applications as Bicep templates in the AppHost](../adr/0013-register-entra-applications-as-bicep.md)
- [ADR 0018: Generate versioned OpenAPI 3.2 documents with ASP.NET Core and Scalar](../adr/0018-generate-versioned-openapi-with-aspnet-core.md)
