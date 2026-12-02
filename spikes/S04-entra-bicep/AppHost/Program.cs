using Aspire.Hosting;

var builder = DistributedApplication.CreateBuilder(args);
var environment = builder.Environment.EnvironmentName;
builder.AddAzureContainerAppEnvironment($"spike-04-{environment}");

// Stand-in for the modules' permission constants. SpikeExtraPermission simulates adding one in code.
List<string> permissions = ["orders.read", "orders.write"];
if (builder.Configuration["SpikeExtraPermission"] is { Length: > 0 } extra) permissions.Add(extra);

var api = builder.AddDotnetProject($"s04-{environment}-api", "../Api/S04.Api.csproj")
    .WithHttpEndpoint(targetPort: 8080)
    .WithExternalHttpEndpoints();

var entra = builder.AddBicepTemplate("entra", "Bicep/entra.bicep")
    .WithParameter("appName", "spike-04")
    .WithParameter("environmentName", environment)
    .WithParameter("permissions", permissions);

// Dev only: the Scalar docs client's SPA redirect URI comes from the API's own endpoint.
if (environment == "dev")
{
    entra.WithParameter("apiEndpoint", api.GetEndpoint("http"));
}

api.WithEnvironment("AzureAd__Instance", "https://login.microsoftonline.com/")
    .WithEnvironment("AzureAd__TenantId", entra.GetOutput("tenantId"))
    .WithEnvironment("AzureAd__ClientId", entra.GetOutput("apiClientId"))
    .WithEnvironment("AzureAd__Audience", entra.GetOutput("audience"))
    // The spike's caller is the deploy identity with no app role; let Identity.Web accept role-less app tokens.
    .WithEnvironment("AzureAd__AllowWebApiToBeAuthorizedByACL", "true")
    .WithEnvironment("DocsClientId", entra.GetOutput("docsClientId"));

builder.Build().Run();
