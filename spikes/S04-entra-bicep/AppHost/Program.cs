using Aspire.Hosting;

var builder = DistributedApplication.CreateBuilder(args);
var environment = builder.Environment.EnvironmentName;
var containerApps = builder.AddAzureContainerAppEnvironment($"spike-04-{environment}");

List<string> permissions = ["orders.read", "orders.write"];
if (builder.Configuration["SpikeExtraPermission"] is { Length: > 0 } extra) permissions.Add(extra);

var api = builder.AddDotnetProject($"s04-{environment}-api", "../Api/S04.Api.csproj")
    .WithHttpEndpoint(targetPort: 8080)
    .WithExternalHttpEndpoints();

var entra = builder.AddBicepTemplate("entra", "Bicep/entra.bicep")
    .WithParameter("appName", "spike-04")
    .WithParameter("environmentName", environment)
    .WithParameter("permissions", permissions);

if (environment == "dev")
{
    entra.WithParameter("apiAppName", api.Resource.Name)
        .WithParameter("containerAppsDomain", containerApps.GetOutput("AZURE_CONTAINER_APPS_ENVIRONMENT_DEFAULT_DOMAIN"));
}

api.WithEnvironment("AzureAd__Instance", "https://login.microsoftonline.com/")
    .WithEnvironment("AzureAd__TenantId", entra.GetOutput("tenantId"))
    .WithEnvironment("AzureAd__ClientId", entra.GetOutput("apiClientId"))
    .WithEnvironment("AzureAd__Audience", entra.GetOutput("audience"))
    .WithEnvironment("AzureAd__AllowWebApiToBeAuthorizedByACL", "true")
    .WithEnvironment("DocsClientId", entra.GetOutput("docsClientId"));

builder.Build().Run();
