using Aspire.Hosting.Azure;
using Azure.Provisioning.AppConfiguration;
using Azure.Provisioning.KeyVault;

namespace Starter.AppHost.Infrastructure;

/// <summary>App Configuration (feature flags only) and Key Vault; both null locally.</summary>
internal sealed record ConfigurationStores(
    IResourceBuilder<AzureAppConfigurationResource>? AppConfiguration,
    IResourceBuilder<AzureKeyVaultResource>? KeyVault);

internal static class Configuration
{
    /// <summary>The connection name the apps' App Configuration provider reads (<c>FeatureFlags.ConnectionName</c>).</summary>
    public const string AppConfigurationName = "config";

    /// <summary>
    /// App Configuration holds feature flags only, toggled at runtime and never written by deployments
    /// (design-configuration.md). Access keys are disabled (Aspire's default); people who toggle flags get App
    /// Configuration Data Owner outside the AppHost. Dev keeps public access, Entra-only, so flags can be toggled from a
    /// laptop (difference #3); prod is private only. Locally flags come from appsettings.Development.json.
    /// Key Vault is provisioned with its private endpoint and read access for the apps, but holds no secrets until a
    /// third-party secret appears (then: AddAzureKeyVaultSecrets in the app).
    /// </summary>
    public static ConfigurationStores AddConfiguration(this IDistributedApplicationBuilder builder, EnvironmentProfile profile, Network? network)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (network is null)
        {
            return new ConfigurationStores(null, null);
        }

        var appConfiguration = builder.AddAzureAppConfiguration(AppConfigurationName)
            .ConfigureInfrastructure(infra =>
            {
                var store = infra.GetProvisionableResources().OfType<AppConfigurationStore>().Single();
                store.SkuName = profile.AppConfigurationSku;
                store.DisableLocalAuth = true;
            });
        network.PrivateEndpoints.AddPrivateEndpoint(appConfiguration);
        if (profile.AppConfigurationPublicAccess)
        {
            // Must come after AddPrivateEndpoint, which turns public access off.
            appConfiguration.ConfigureInfrastructure(infra =>
                infra.GetProvisionableResources().OfType<AppConfigurationStore>().Single().PublicNetworkAccess = AppConfigurationPublicNetworkAccess.Enabled);
        }

        var keyVault = builder.AddAzureKeyVault("kv")
            .ConfigureInfrastructure(infra =>
            {
                var vault = infra.GetProvisionableResources().OfType<KeyVaultService>().Single();
                vault.Properties.EnableRbacAuthorization = true;
                if (profile.KeyVaultPurgeProtection)
                {
                    vault.Properties.EnablePurgeProtection = true;
                }
            });
        network.PrivateEndpoints.AddPrivateEndpoint(keyVault);

        return new ConfigurationStores(appConfiguration, keyVault);
    }
}
