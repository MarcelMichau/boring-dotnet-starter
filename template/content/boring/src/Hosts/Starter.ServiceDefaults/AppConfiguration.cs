using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.AzureAppConfiguration;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// The App Configuration source every host adds after its own files and environment variables in Azure
/// (design-configuration.md, "Configuration sources"): runtime settings (unlabelled key-values under <c>Runtime:</c>)
/// and feature flags, both refreshed. Shared settings aren't here: the AppHost forwards them as environment variables.
/// Locally, in tests, and in hosts the AppHost gives no store (the MigrationService), runtime settings and flags come
/// from the hosts' own appsettings and test configuration.
/// </summary>
public static class AppConfiguration
{
    /// <summary>The connection name the AppHost wires in Azure (<c>ConnectionStrings__config</c>: the store's endpoint).</summary>
    public const string ConnectionName = "config";

    /// <summary>The key filter for runtime settings: people-owned values, refreshed like flags.</summary>
    public const string RuntimeKeyFilter = "Runtime:*";

    /// <summary>How often runtime settings and flags refresh from App Configuration (the provider's default).</summary>
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(30);

    /// <summary>Adds runtime settings and flags from App Configuration when the AppHost wired a store.</summary>
    public static TBuilder AddAppConfiguration<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        if (string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString(ConnectionName)))
        {
            return builder;
        }

        // Aspire's client integration: the app's managed identity, tracing and a health check. Optional stays false, so
        // an unreachable store fails startup and the previous revision keeps serving.
        builder.AddAzureAppConfiguration(ConnectionName, configureOptions: options =>
            // Selecting anything replaces the provider's default (every unlabelled key-value).
            options.Select(RuntimeKeyFilter)
                .ConfigureRefresh(refresh => refresh.RegisterAll().SetRefreshInterval(RefreshInterval))
                .UseFeatureFlags(flags => flags.SetRefreshInterval(RefreshInterval)));
        builder.Services.AddAzureAppConfiguration();
        return builder;
    }
}
