using System.Text.Json;
using Aspire.Hosting.Azure;
using Aspire.Hosting.Azure.AppContainers;
using Starter.Modules;

namespace Starter.AppHost.Infrastructure;

/// <summary>The API app registration and, in dev, the docs client pre-authorisation; null locally (dotnet user-jwts).</summary>
internal sealed record EntraRegistrations(IResourceBuilder<AzureBicepResource> Entra, IResourceBuilder<AzureBicepResource>? PreAuthorization);

internal static class Identity
{
    /// <summary>
    /// The application's short name in Entra and Azure: the API registers as <c>&lt;name&gt;-api-&lt;env&gt;</c>.
    /// <c>dotnet new boring -n Acme.Shop</c> sets it to <c>acme-shop</c>.
    /// </summary>
    public static readonly string ApplicationName = "Starter".ToLowerInvariant().Replace('.', '-');

    /// <summary>The API's resource name; Container Apps names the app after it, which the docs redirect URI relies on.</summary>
    public const string ApiName = "api";

    /// <summary>
    /// Entra app registrations as Bicep with the Microsoft Graph extension (design-api-pipeline.md, S04): the API's scopes
    /// and app roles come from the modules' permission constants, so adding a permission in code adds it to Entra on
    /// the next deploy. Dev also gets the Scalar docs client and a second template that pre-authorises it.
    /// </summary>
    public static EntraRegistrations? AddIdentity(
        this IDistributedApplicationBuilder builder, EnvironmentProfile profile, IResourceBuilder<AzureContainerAppEnvironmentResource>? containerApps)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!profile.IsAzure || containerApps is null)
        {
            return null;
        }

        var environmentName = profile.Name.ToLowerInvariant();
        var permissions = JsonSerializer.Serialize(ModuleCatalog.Permissions.Select(permission =>
            new { scope = permission, appRole = Starter.Modularity.Permissions.AppRoleFor(permission) }));

        var entra = builder.AddBicepTemplate("entra", "Infrastructure/Bicep/entra.bicep")
            .WithParameter("appName", ApplicationName)
            .WithParameter("environmentName", environmentName)
            .WithParameter("permissions", permissions);

        if (!profile.DocsClient)
        {
            return new EntraRegistrations(entra, null);
        }

        // The environment's default domain plus the API's name, not api.GetEndpoint(...), which deadlocks `aspire deploy` (S04).
        entra.WithParameter("apiAppName", ApiName)
            .WithParameter("containerAppsDomain", containerApps.GetOutput("AZURE_CONTAINER_APPS_ENVIRONMENT_DEFAULT_DOMAIN"));

        var preAuthorization = builder.AddBicepTemplate("entra-preauth", "Infrastructure/Bicep/entra-preauth.bicep")
            .WithParameter("appName", ApplicationName)
            .WithParameter("environmentName", environmentName)
            .WithParameter("scopes", entra.GetOutput("scopes"))
            .WithParameter("docsClientId", entra.GetOutput("docsClientId"));

        return new EntraRegistrations(entra, preAuthorization);
    }
}
