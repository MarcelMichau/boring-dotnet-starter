using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Starter.Testing;

/// <summary>
/// The AppHost's shared settings for an app environment (design-configuration.md, "Shared settings"), read from the
/// AppHost's own <c>appsettings.json</c>, linked into the test output. The AppHost gives them to every app and job as
/// environment variables; in-process hosts (<see cref="ApiFactory"/>, <see cref="HostCapture"/>) get the same values.
/// </summary>
public static class AppHostSettings
{
    /// <summary>The AppHost's <c>appsettings.json</c> in the test output (its own name: each host's appsettings.json lands there too).</summary>
    public const string FileName = "Starter.AppHost.appsettings.json";

    public static IReadOnlyList<KeyValuePair<string, string>> SharedFor(string environment) =>
        SharedSettings.For(
            new ConfigurationBuilder().AddJsonFile(Path.Combine(AppContext.BaseDirectory, FileName), optional: false, reloadOnChange: false).Build(),
            environment);
}
