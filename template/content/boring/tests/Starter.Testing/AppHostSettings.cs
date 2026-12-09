using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Starter.Testing;

public static class AppHostSettings
{
    private const string FileName = "Starter.AppHost.appsettings.json";

    public static IReadOnlyList<KeyValuePair<string, string>> SharedFor(string environment) =>
        SharedSettings.For(
            new ConfigurationBuilder().AddJsonFile(Path.Combine(AppContext.BaseDirectory, FileName), optional: false, reloadOnChange: false).Build(),
            environment);
}
