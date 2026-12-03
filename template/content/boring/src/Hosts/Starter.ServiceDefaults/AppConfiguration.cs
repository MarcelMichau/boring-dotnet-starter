using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.AzureAppConfiguration;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// The configuration sources every host adds after its own files and environment variables
/// (design-configuration.md, "Configuration sources"):
/// <list type="number">
/// <item>shared settings: the App Configuration snapshot named by <c>SharedSettings:Snapshot</c> in Azure, the
/// <c>config/shared*.json</c> files locally and in tests;</item>
/// <item>runtime settings: unlabelled key-values under <c>Runtime:</c>, refreshed (Azure only);</item>
/// <item>feature flags, refreshed (Azure only).</item>
/// </list>
/// Locally and in tests, runtime settings and flags come from the hosts' own appsettings and test configuration.
/// </summary>
public static class AppConfiguration
{
    /// <summary>The connection name the AppHost wires in Azure (<c>ConnectionStrings__config</c>: the store's endpoint).</summary>
    public const string ConnectionName = "config";

    /// <summary>The key filter for runtime settings: people-owned values, refreshed like flags.</summary>
    public const string RuntimeKeyFilter = "Runtime:*";

    /// <summary>How often runtime settings and flags refresh from App Configuration (the provider's default).</summary>
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Adds shared settings, runtime settings and flags. With <paramref name="sharedSettingsFromFiles"/>, the host reads
    /// shared settings from the files even in Azure and doesn't connect to App Configuration as a configuration source:
    /// the MigrationService does this, because it writes the snapshot the other hosts load.
    /// </summary>
    public static TBuilder AddAppConfiguration<TBuilder>(this TBuilder builder, bool sharedSettingsFromFiles = false)
        where TBuilder : IHostApplicationBuilder
    {
        var connection = builder.Configuration.GetConnectionString(ConnectionName);
        if (sharedSettingsFromFiles || string.IsNullOrWhiteSpace(connection))
        {
            builder.Configuration.AddSharedSettingsFiles(builder.Environment.EnvironmentName);
            return builder;
        }

        // Null when the environment has no shared settings: the AppHost then sets no snapshot and none is written.
        var snapshot = builder.Configuration[SharedSettings.SnapshotKey];

        // Aspire's client integration: the app's managed identity, tracing and a health check. Optional stays false, so
        // an unreachable store or a missing snapshot fails startup and the previous revision keeps serving.
        builder.AddAzureAppConfiguration(ConnectionName, configureOptions: options =>
        {
            if (!string.IsNullOrWhiteSpace(snapshot))
            {
                options.SelectSnapshot(snapshot);
            }

            // Selecting anything replaces the provider's default (every unlabelled key-value). RegisterAll watches only
            // the key-value selections: a snapshot has no change detection, since it can't change (verified in the
            // provider's source, 8.6.1).
            options.Select(RuntimeKeyFilter)
                .ConfigureRefresh(refresh => refresh.RegisterAll().SetRefreshInterval(RefreshInterval))
                .UseFeatureFlags(flags => flags.SetRefreshInterval(RefreshInterval));
        });
        builder.Services.AddAzureAppConfiguration();
        return builder;
    }
}
