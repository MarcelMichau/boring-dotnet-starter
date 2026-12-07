using Acme.Shop.Messaging;
using Acme.Shop.Modules;
using Acme.Shop.Platform;
using Acme.Shop.Platform.Features;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddApiPlatform();
builder.Services.AddOutboxMessaging(ModuleCatalog.Messaging);

foreach (var module in ModuleCatalog.All)
{
    module.AddApi(builder);
}

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAppConfigurationRefresh();
app.UseAuthentication();
app.UseCallerTelemetry();
app.UseAuthorization();
app.UseRateLimiter();
app.UseRequestTimeouts();

app.MapHealthEndpoints();
app.MapApiDocs();

var api = app.MapApi();

foreach (var module in ModuleCatalog.All)
{
    module.MapApi(api);
}

app.Run();
