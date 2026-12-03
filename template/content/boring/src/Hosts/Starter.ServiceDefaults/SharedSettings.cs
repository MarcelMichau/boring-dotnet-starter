using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// Shared settings: the settings more than one host reads, kept once in <c>config/shared.json</c> +
/// <c>config/shared.{Environment}.json</c> (design-configuration.md, "Shared settings: how they reach App Configuration").
/// The files are linked into every host's output. Locally and in tests the hosts read them directly; in Azure the
/// AppHost names the snapshot from them at publish time and the MigrationService job writes that snapshot, both
/// through <see cref="Read"/> and <see cref="SnapshotNameFor"/>, so the two always agree.
/// </summary>
public static class SharedSettings
{
    /// <summary>The snapshot an app revision loads (<c>SharedSettings__Snapshot</c>, set by the AppHost in Azure).</summary>
    public const string SnapshotKey = "SharedSettings:Snapshot";

    /// <summary>Prefix of every shared-settings snapshot name.</summary>
    public const string SnapshotPrefix = "shared-";

    /// <summary>Where the files are in a host's output (and in its container image).</summary>
    public static string DefaultDirectory { get; } = Path.Combine(AppContext.BaseDirectory, "config");

    /// <summary>Adds <c>shared.json</c> and <c>shared.{environment}.json</c> as JSON sources, in that order.</summary>
    public static IConfigurationBuilder AddSharedSettingsFiles(this IConfigurationBuilder configuration, string environmentName, string? directory = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentName);
        directory ??= DefaultDirectory;

        return configuration
            .AddJsonFile(Path.Combine(directory, "shared.json"), optional: false, reloadOnChange: false)
            .AddJsonFile(Path.Combine(directory, $"shared.{environmentName}.json"), optional: true, reloadOnChange: false);
    }

    /// <summary>
    /// The shared key-values for an environment, flattened by the JSON configuration provider itself
    /// (<c>Section:Key</c>, arrays as <c>Section:0</c>) and sorted by key. Sections without a value are left out.
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> Read(string environmentName, string? directory = null) =>
        [.. new ConfigurationBuilder()
            .AddSharedSettingsFiles(environmentName, directory)
            .Build()
            .AsEnumerable()
            .Where(pair => pair.Value is not null)
            .Select(pair => KeyValuePair.Create(pair.Key, pair.Value!))
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)];

    /// <summary>
    /// <c>shared-&lt;hash&gt;</c>: the first 16 hex characters of the SHA-256 of the sorted key-values. The same settings
    /// always give the same name, and any change gives a new one. Null when there are no shared settings: then there is
    /// no snapshot to write or load.
    /// </summary>
    public static string? SnapshotNameFor(IReadOnlyList<KeyValuePair<string, string>> settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.Count == 0)
        {
            return null;
        }

        // A JSON array of [key, value] pairs: unambiguous, whatever characters keys and values contain.
        var canonical = JsonSerializer.SerializeToUtf8Bytes(
            settings.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => new[] { pair.Key, pair.Value }));
        var hash = Convert.ToHexStringLower(SHA256.HashData(canonical));
        return SnapshotPrefix + hash[..16];
    }

    /// <summary>The label the job stages a snapshot's key-values under: the snapshot name's hash part.</summary>
    public static string StagingLabelFor(string snapshotName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshotName);
        return snapshotName.StartsWith(SnapshotPrefix, StringComparison.Ordinal)
            ? snapshotName[SnapshotPrefix.Length..]
            : throw new ArgumentException($"'{snapshotName}' is not a shared-settings snapshot name.", nameof(snapshotName));
    }
}
