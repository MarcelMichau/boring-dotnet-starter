namespace Starter.AppHost.Infrastructure;

/// <summary>
/// Durable Task Scheduler (emulator locally). Removed by <c>dotnet new boring --workflows false</c>.
/// </summary>
internal static class Workflows
{
    public static void AddWorkflows(this IDistributedApplicationBuilder builder, EnvironmentProfile profile)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(profile);

        // TODO(phase 6, after spike S13): Durable Task Scheduler resource (emulator locally, private endpoint check in Azure).
    }
}
