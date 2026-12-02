namespace Starter.Worker.Workflows;

/// <summary>
/// Registers the Durable Task Scheduler worker and the modules' orchestrations.
/// Removed by <c>dotnet new boring --workflows false</c>.
/// </summary>
internal static class WorkflowsRegistration
{
    public static IHostApplicationBuilder AddWorkflows(this IHostApplicationBuilder builder)
    {
        // TODO(phase 6, after spike S13): Durable Task Scheduler worker (emulator locally) + module orchestrations.
        return builder;
    }
}
