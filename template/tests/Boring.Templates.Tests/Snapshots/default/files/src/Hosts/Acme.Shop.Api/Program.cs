using Acme.Shop.Api;
using Acme.Shop.Modules;
using Acme.Shop.Platform;
using Acme.Shop.Platform.Features;

var app = ApiHost.CreateBuilder(args).Build();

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
