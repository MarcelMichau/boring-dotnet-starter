using Starter.Modularity;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();     // OpenTelemetry, health checks, resilience, service discovery
builder.AddApiPlatform();         // ProblemDetails now; auth, versioning, OpenAPI, ... in phase 2

// Modules: one explicit line per module (`dotnet new boring-module` prints it), e.g.
// builder.AddOrders();

var app = builder.Build();

app.UseExceptionHandler();        // unexpected exceptions -> 500 ProblemDetails
app.UseStatusCodePages();         // bare 4xx/5xx -> ProblemDetails

app.MapHealthEndpoints();         // /health/live, /health/ready: anonymous, no details

var api = app.MapApi();           // the route group every module maps into

// Modules: one explicit line per module, e.g.
// api.MapOrders();

app.Run();
