using DurableTask.Core.Exceptions;
using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;

namespace Starter.Orders.IntegrationTests;

/// <summary>
/// A Durable Task client that records the orchestrations a module starts, honouring dedupe statuses the way the
/// scheduler does (a started ID refuses a second start). The scheduler itself runs only in the system tests.
/// </summary>
internal sealed class RecordingWorkflowClient() : DurableTaskClient("recording")
{
    private readonly Dictionary<string, (TaskName Name, object? Input)> _started = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, (TaskName Name, object? Input)> Started
    {
        get
        {
            lock (_started)
            {
                return new Dictionary<string, (TaskName, object?)>(_started, StringComparer.Ordinal);
            }
        }
    }

    public override Task<string> ScheduleNewOrchestrationInstanceAsync(
        TaskName orchestratorName, object? input = null, StartOrchestrationOptions? options = null, CancellationToken cancellation = default)
    {
        var id = options?.InstanceId ?? Guid.NewGuid().ToString("N");
        lock (_started)
        {
            if (_started.ContainsKey(id) && options?.DedupeStatuses is { Count: > 0 })
            {
                throw new OrchestrationAlreadyExistsException($"An Orchestration instance with the ID '{id}' already exists.");
            }

            _started[id] = (orchestratorName, input);
        }

        return Task.FromResult(id);
    }

    public override ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public override AsyncPageable<OrchestrationMetadata> GetAllInstancesAsync(OrchestrationQuery? filter = null) => throw new NotSupportedException();

    public override Task<OrchestrationMetadata?> GetInstancesAsync(string instanceId, bool getInputsAndOutputs = false, CancellationToken cancellation = default) =>
        throw new NotSupportedException();

    public override Task RaiseEventAsync(string instanceId, string eventName, object? eventPayload = null, CancellationToken cancellation = default) =>
        throw new NotSupportedException();

    public override Task ResumeInstanceAsync(string instanceId, string? reason = null, CancellationToken cancellation = default) =>
        throw new NotSupportedException();

    public override Task SuspendInstanceAsync(string instanceId, string? reason = null, CancellationToken cancellation = default) =>
        throw new NotSupportedException();

    public override Task<OrchestrationMetadata> WaitForInstanceCompletionAsync(string instanceId, bool getInputsAndOutputs = false, CancellationToken cancellation = default) =>
        throw new NotSupportedException();

    public override Task<OrchestrationMetadata> WaitForInstanceStartAsync(string instanceId, bool getInputsAndOutputs = false, CancellationToken cancellation = default) =>
        throw new NotSupportedException();
}
