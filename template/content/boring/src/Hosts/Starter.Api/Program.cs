using Starter.Modularity;
using Starter.Modularity.Features;
//#if (sampleModule)
using Starter.Orders;
//#endif

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();     // OpenTelemetry, health checks, resilience, service discovery
builder.AddApiPlatform();         // auth, authz, versioning, OpenAPI, ProblemDetails, validation, JSON,
                                  // idempotency store, rate limits, timeouts

// Modules: one explicit line per module (`dotnet new boring-module` prints it).
//#if (sampleModule)
builder.AddOrders();
//#endif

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

// Modules: one explicit line per module.
//#if (sampleModule)
api.MapOrders();
//#endif

app.Run();
