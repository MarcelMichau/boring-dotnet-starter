using Microsoft.Extensions.Hosting;

namespace Starter.AppHost;

/// <summary>
/// Everything that differs between Local, dev and prod, resolved once from the AppHost's environment
/// (<c>aspire run</c> → Development; <c>aspire deploy --environment dev|prod</c>). Infrastructure code reads
/// these knobs instead of checking environment names (design-environments.md).
/// </summary>
/// <param name="Name">Local, Dev or Prod.</param>
/// <param name="IsAzure">True for the Azure environments (dev, prod).</param>
/// <param name="AppEnvironment">ASPNETCORE_ENVIRONMENT / DOTNET_ENVIRONMENT for the apps (exact casing; Linux file names are case-sensitive).</param>
internal sealed record EnvironmentProfile(string Name, bool IsAzure, string AppEnvironment)
{
    public static readonly EnvironmentProfile Local = new("Local", IsAzure: false, AppEnvironment: "Development");
    public static readonly EnvironmentProfile Dev = new("Dev", IsAzure: true, AppEnvironment: "Dev");
    public static readonly EnvironmentProfile Prod = new("Prod", IsAzure: true, AppEnvironment: "Prod");

    // TODO(phase 3): SKUs, replica counts, zone redundancy, network shape, ingress, retention (design-environments.md tables).

    public static EnvironmentProfile From(IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);

        return environment.EnvironmentName.ToUpperInvariant() switch
        {
            "DEVELOPMENT" => Local,
            "DEV" => Dev,
            "PROD" => Prod,
            var other => throw new InvalidOperationException(
                $"Unknown AppHost environment '{other}'. Use `aspire run` (Development) or `aspire deploy --environment dev|prod`."),
        };
    }
}
