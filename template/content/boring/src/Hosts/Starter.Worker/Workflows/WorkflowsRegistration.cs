using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using Microsoft.DurableTask.Client.AzureManaged;
using Microsoft.DurableTask.Worker;
using Microsoft.DurableTask.Worker.AzureManaged;

namespace Starter.Worker.Workflows;

internal static class WorkflowsRegistration
{
    public const string ConnectionName = "workflows";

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
