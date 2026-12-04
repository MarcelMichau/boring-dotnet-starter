using Acme.Shop.Messaging;
using Acme.Shop.Modules;
using Acme.Shop.Platform;
using Acme.Shop.Platform.Features;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();     // OpenTelemetry, health checks, resilience, service discovery
builder.AddApiPlatform();         // auth, authz, versioning, OpenAPI, ProblemDetails, validation, JSON,
                                  // idempotency store, rate limits, timeouts
builder.Services.AddOutboxMessaging(ModuleCatalog.Messaging);

// Modules: every module in ModuleCatalog.All (src/Modules/Acme.Shop.Modules), the one explicit list.
foreach (var module in ModuleCatalog.All)
{
    module.AddApi(builder);
}

var app = builder.Build();

app.UseExceptionHandler();        // unexpected exceptions -> 500 ProblemDetails
app.UseStatusCodePages();         // bare 4xx/5xx -> ProblemDetails
app.UseAppConfigurationRefresh(); // flags + runtime settings refresh from App Configuration in Azure (no-op locally)
app.UseAuthentication();
app.UseCallerTelemetry();         // enduser.id, caller type and client app on the request span and its logs
app.UseAuthorization();
app.UseRateLimiter();             // after auth: partitions by caller identity
app.UseRequestTimeouts();

app.MapHealthEndpoints();         // /health/live, /health/ready: anonymous, no details
app.MapApiDocs();                 // /openapi/v1.json + /scalar/: only when Api:Docs:Enabled

var api = app.MapApi();           // versioned group /v{version:apiVersion}, requires auth + rate limit

foreach (var module in ModuleCatalog.All)
{
    module.MapApi(api);
}

app.Run();
