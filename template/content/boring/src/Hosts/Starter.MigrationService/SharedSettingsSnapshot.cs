using System.Data.Common;
using Azure;
using Azure.Data.AppConfiguration;
using Azure.Identity;

namespace Starter.MigrationService;

/// <summary>
/// Writes the shared-settings snapshot the new app revisions load (design-configuration.md, "Shared settings: how they
/// reach App Configuration"). Runs in the migration job inside the VNet, before migrations and before any revision
/// changes, so a failure stops the rollout. Gap filled: App Configuration has snapshots but no deploy step that imports
/// files as a snapshot into a private store.
/// </summary>
internal sealed partial class SharedSettingsSnapshot(
    ConfigurationClient client,
    IConfiguration configuration,
    IHostEnvironment environment,
    TimeProvider clock,
    ILogger<SharedSettingsSnapshot> logger)
{
    /// <summary>Older <c>shared-*</c> snapshots are archived; archived ones keep working until the store's retention expires them.</summary>
    public const int SnapshotsKept = 10;

    public async Task EnsureAsync(CancellationToken cancellationToken)
    {
        var settings = SharedSettings.Read(environment.EnvironmentName);
        var name = SharedSettings.SnapshotNameFor(settings);
        var expected = configuration[SharedSettings.SnapshotKey];
        if (!string.Equals(name, string.IsNullOrWhiteSpace(expected) ? null : expected, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"The AppHost named the shared-settings snapshot '{expected}', but this image's config/shared*.json gives '{name}'. " +
                "The image and the deployment were built from different commits.");
        }

        if (name is null)
        {
            LogNoSharedSettings(logger, environment.EnvironmentName);
            return;
        }

        if (await ExistsAsync(name, cancellationToken))
        {
            LogExists(logger, name);
        }
        else
        {
            await CreateAsync(name, settings, cancellationToken);
        }

        await ArchiveOlderAsync(name, cancellationToken);
    }

    /// <summary>A ready snapshot is reused. An archived one (a rollback to settings from more than ten deploys ago) is recovered.</summary>
    private async Task<bool> ExistsAsync(string name, CancellationToken cancellationToken)
    {
        try
        {
            var snapshot = (await client.GetSnapshotAsync(name, cancellationToken: cancellationToken)).Value;
            if (snapshot.Status == ConfigurationSnapshotStatus.Archived)
            {
                await client.RecoverSnapshotAsync(name, cancellationToken);
                LogRecovered(logger, name);
                return true;
            }

            return snapshot.Status == ConfigurationSnapshotStatus.Ready
                ? true
                : throw new InvalidOperationException($"Snapshot '{name}' exists with status {snapshot.Status}; it can't be loaded or replaced.");
        }
        catch (RequestFailedException exception) when (exception.Status == 404)
        {
            return false;
        }
    }

    private async Task CreateAsync(string name, IReadOnlyList<KeyValuePair<string, string>> settings, CancellationToken cancellationToken)
    {
        // Staged under a label only this content uses; a retry after a failed run rewrites the same values.
        var label = SharedSettings.StagingLabelFor(name);
        foreach (var (key, value) in settings)
        {
            await client.SetConfigurationSettingAsync(new ConfigurationSetting(key, value, label), cancellationToken: cancellationToken);
        }

        try
        {
            var snapshot = new ConfigurationSnapshot([new ConfigurationSettingsFilter("*") { Label = label }])
            {
                SnapshotComposition = SnapshotComposition.Key,   // the provider loads only key-composition snapshots
            };
            await client.CreateSnapshotAsync(WaitUntil.Completed, name, snapshot, cancellationToken);
            LogCreated(logger, name, settings.Count);
        }
        catch (RequestFailedException exception) when (exception.Status == 409)
        {
            LogExists(logger, name);   // another deploy created it first
        }

        // The snapshot holds its own copy; the staged key-values would otherwise stay in the store.
        foreach (var (key, _) in settings)
        {
            await client.DeleteConfigurationSettingAsync(key, label, cancellationToken);
        }
    }

    private async Task ArchiveOlderAsync(string current, CancellationToken cancellationToken)
    {
        var selector = new SnapshotSelector { NameFilter = SharedSettings.SnapshotPrefix + "*" };
        selector.Status.Add(ConfigurationSnapshotStatus.Ready);

        var ready = new List<ConfigurationSnapshot>();
        await foreach (var snapshot in client.GetSnapshotsAsync(selector, cancellationToken))
        {
            ready.Add(snapshot);
        }

        // Newest first by creation time; the snapshot this deploy uses is kept whatever its age (a recovered one is old).
        var older = ready
            .Where(snapshot => snapshot.Name != current)
            .OrderByDescending(snapshot => snapshot.CreatedOn ?? clock.GetUtcNow())
            .Skip(SnapshotsKept - 1);
        foreach (var snapshot in older)
        {
            await client.ArchiveSnapshotAsync(snapshot.Name, cancellationToken);
            LogArchived(logger, snapshot.Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "No shared settings for {Environment}; no snapshot to write.")]
    private static partial void LogNoSharedSettings(ILogger logger, string environment);

    [LoggerMessage(Level = LogLevel.Information, Message = "Shared-settings snapshot {Snapshot} already exists.")]
    private static partial void LogExists(ILogger logger, string snapshot);

    [LoggerMessage(Level = LogLevel.Information, Message = "Shared-settings snapshot {Snapshot} was archived; recovered it.")]
    private static partial void LogRecovered(ILogger logger, string snapshot);

    [LoggerMessage(Level = LogLevel.Information, Message = "Created shared-settings snapshot {Snapshot} with {Count} key-value(s).")]
    private static partial void LogCreated(ILogger logger, string snapshot, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Archived shared-settings snapshot {Snapshot}.")]
    private static partial void LogArchived(ILogger logger, string snapshot);
}

internal static class SharedSettingsSnapshotRegistration
{
    /// <summary>
    /// Registers the snapshot writer when the AppHost wires App Configuration (Azure); locally there is no store and
    /// the hosts read the files. The client uses the same credential as Aspire's App Configuration integration
    /// (<c>DefaultAzureCredential</c>, which picks up the job's user-assigned identity from <c>AZURE_CLIENT_ID</c>).
    /// There is no Aspire client integration for <c>Azure.Data.AppConfiguration</c>.
    /// </summary>
    public static IHostApplicationBuilder AddSharedSettingsSnapshot(this IHostApplicationBuilder builder)
    {
        var connection = builder.Configuration.GetConnectionString(AppConfiguration.ConnectionName);
        if (string.IsNullOrWhiteSpace(connection))
        {
            return builder;
        }

        var endpoint = Uri.TryCreate(connection, UriKind.Absolute, out var uri)
            ? uri
            : new Uri((string)new DbConnectionStringBuilder { ConnectionString = connection }["Endpoint"]);
        builder.Services.AddSingleton(new ConfigurationClient(endpoint, new DefaultAzureCredential()));
        builder.Services.AddSingleton<SharedSettingsSnapshot>();
        return builder;
    }
}
