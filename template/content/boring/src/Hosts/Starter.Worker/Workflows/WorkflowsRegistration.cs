using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using Microsoft.DurableTask.Client.AzureManaged;
using Microsoft.DurableTask.Worker;
using Microsoft.DurableTask.Worker.AzureManaged;

namespace Starter.Worker.Workflows;

/// <summary>
/// The Durable Task Scheduler worker and client (design-messaging.md, "Long workflows"; S13). Locally the AppHost's
/// emulator; in Azure the scheduler behind its private endpoint, reached with the Worker's managed identity. Both come
/// from <c>ConnectionStrings:workflows</c>. Removed by <c>dotnet new boring --workflows false</c>.
/// </summary>
internal static class WorkflowsRegistration
{
    public const string ConnectionName = "workflows";

    /// <summary>Hosts the modules' orchestrations and activities; each module adds its own (one line per module).</summary>
    public static IHostApplicationBuilder AddWorkflows(this IHostApplicationBuilder builder, Action<DurableTaskRegistry> modules)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(modules);

        var connectionString = builder.Configuration.GetConnectionString(ConnectionName)
            ?? throw new InvalidOperationException(
                $"ConnectionStrings:{ConnectionName} is not set. The AppHost sets it (the emulator locally, the scheduler in Azure).");

        builder.Services.AddDurableTaskWorker(worker => worker
            .AddTasks(modules)
            .UseDurableTaskScheduler(connectionString));
        builder.Services.AddDurableTaskClient(client => client.UseDurableTaskScheduler(connectionString));
        return builder;
    }
}
