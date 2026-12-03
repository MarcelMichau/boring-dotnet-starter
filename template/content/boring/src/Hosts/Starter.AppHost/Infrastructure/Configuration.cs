using Aspire.Hosting.Azure;
using Azure.Provisioning.AppConfiguration;
using Azure.Provisioning.KeyVault;

using Microsoft.Extensions.Hosting;

namespace Starter.AppHost.Infrastructure;

/// <summary>App Configuration (flags, runtime settings, shared-settings snapshots) and Key Vault; both null locally.</summary>
internal sealed record ConfigurationStores(
    IResourceBuilder<AzureAppConfigurationResource>? AppConfiguration,
    IResourceBuilder<AzureKeyVaultResource>? KeyVault);

internal static class Configuration
{
    /// <summary>The connection name the apps' App Configuration provider reads (<c>AppConfiguration.ConnectionName</c>).</summary>
    public const string AppConfigurationName = AppConfiguration.ConnectionName;

    /// <summary>
    /// App Configuration holds feature flags and runtime settings, which people change at runtime and deployments never
    /// write, and the shared-settings snapshots, which only the migration job writes (design-configuration.md). Access
    /// keys are disabled (Aspire's default); people who toggle flags or change runtime settings get App Configuration
    /// Data Owner outside the AppHost. Dev keeps public access, Entra-only, so they can work from a laptop (difference
    /// #3); prod is private only. Locally flags and runtime settings come from appsettings.Development.json and shared
    /// settings from config/shared*.json.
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
                if (profile.AppConfigurationPurgeProtection)
                {
                    store.EnablePurgeProtection = true;
                }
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
                vault.Properties.EnableSoftDelete = true;   // Azure's default, stated for PSRule (Azure.KeyVault.SoftDelete)
                // Private endpoint only: deny everything else, trusted Azure services included (Azure.KeyVault.Firewall).
                vault.Properties.NetworkRuleSet = new KeyVaultNetworkRuleSet
                {
                    DefaultAction = KeyVaultNetworkRuleAction.Deny,
                    Bypass = KeyVaultNetworkRuleBypassOption.None,
                };
                if (profile.KeyVaultPurgeProtection)
                {
                    vault.Properties.EnablePurgeProtection = true;
                }
            });
        network.PrivateEndpoints.AddPrivateEndpoint(keyVault);

        return new ConfigurationStores(appConfiguration, keyVault);
    }
}
