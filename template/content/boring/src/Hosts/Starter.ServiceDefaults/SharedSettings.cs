using Microsoft.Extensions.Configuration;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// Shared settings: the settings more than one host reads (design-configuration.md, "Shared settings"). They live once,
/// in the AppHost's <c>appsettings.json</c> under <c>SharedSettings</c>, with one overlay per app environment under
/// <c>SharedSettings:Environments:&lt;Development|Testing|Dev|Prod&gt;</c>. The AppHost forwards them to every app and
/// job as environment variables, so they are part of each revision and roll back with it; the tests load the same file
/// (<c>Starter.Testing</c>). Both go through <see cref="For"/>, so they always agree.
/// </summary>
public static class SharedSettings
{
    /// <summary>The AppHost configuration section holding the shared settings.</summary>
    public const string SectionName = "SharedSettings";

    /// <summary>The subsection of <see cref="SectionName"/> holding one overlay per app environment.</summary>
    public const string EnvironmentsKey = "Environments";

    /// <summary>The app environment names an overlay may have: local runs, tests, and the two Azure environments.</summary>
    public static IReadOnlyList<string> EnvironmentNames { get; } = ["Development", "Testing", "Dev", "Prod"];

    /// <summary>
    /// The shared key-values for an app environment: the base values with that environment's overlay on top, flattened
    /// like configuration keys (<c>Section:Key</c>, arrays as <c>Section:0</c>) and sorted by key.
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> For(IConfiguration appHostConfiguration, string environmentName)
    {
        ArgumentNullException.ThrowIfNull(appHostConfiguration);
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentName);

        var section = appHostConfiguration.GetSection(SectionName);
        var settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in section.AsEnumerable(makePathsRelative: true))
        {
            if (value is not null && !key.StartsWith(EnvironmentsKey + ConfigurationPath.KeyDelimiter, StringComparison.OrdinalIgnoreCase))
            {
                settings[key] = value;
            }
        }

        foreach (var (key, value) in section.GetSection(ConfigurationPath.Combine(EnvironmentsKey, environmentName)).AsEnumerable(makePathsRelative: true))
        {
            if (value is not null)
            {
                settings[key] = value;
            }
        }

        return [.. settings.OrderBy(pair => pair.Key, StringComparer.Ordinal)];
    }

    /// <summary>The environment variable a configuration key becomes (<c>Orders:Limit</c> → <c>Orders__Limit</c>).</summary>
    public static string EnvironmentVariableName(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return key.Replace(ConfigurationPath.KeyDelimiter, "__", StringComparison.Ordinal);
    }
}
