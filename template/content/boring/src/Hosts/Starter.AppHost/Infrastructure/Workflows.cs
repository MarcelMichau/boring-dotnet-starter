using Aspire.Hosting.Azure;

namespace Starter.AppHost.Infrastructure;

/// <summary>The Durable Task Scheduler: the emulator's task hub locally, the Bicep template in Azure.</summary>
internal sealed record WorkflowsBackend(
    IResourceBuilder<IResourceWithConnectionString>? Emulator,
    IResourceBuilder<AzureBicepResource>? Azure);

/// <summary>
/// Durable Task Scheduler (design-environments.md, S13). Removed by <c>dotnet new boring --workflows false</c>.
/// </summary>
internal static class Workflows
{
    /// <summary>The connection name the Worker's Durable Task client and worker read (<c>ConnectionStrings__workflows</c>).</summary>
    public const string ConnectionName = "workflows";

    /// <summary>
    /// Locally (and in system tests) Aspire's Durable Task Scheduler emulator with one task hub. In Azure,
    /// <c>Bicep/workflows.bicep</c>: Aspire's integration doesn't publish (gap filled, S13). Consumption by default,
    /// Dedicated with <c>Parameters__dts_capacity_units</c>; a private endpoint and no public access in both environments.
    /// </summary>
    public static WorkflowsBackend AddWorkflows(this IDistributedApplicationBuilder builder, EnvironmentProfile profile, Network? network)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (network is null)
        {
#pragma warning disable ASPIREDURABLETASK001 // Aspire's Durable Task hosting is experimental; we use only the emulator.
            var hub = builder.AddDurableTaskScheduler("scheduler")
                .RunAsEmulator()
                .AddTaskHub(ConnectionName)
                .WithTaskHubName(ConnectionName);
#pragma warning restore ASPIREDURABLETASK001
            return new WorkflowsBackend(builder.CreateResourceBuilder<IResourceWithConnectionString>(hub.Resource), null);
        }

        var scheduler = builder.AddBicepTemplate(ConnectionName, "Infrastructure/Bicep/workflows.bicep")
            .WithParameter("taskHubName", ConnectionName)
            .WithParameter("capacityUnits", profile.DtsCapacityUnits.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .WithParameter("vnetId", network.VirtualNetwork.GetOutput("id"))
            .WithParameter("privateEndpointSubnetId", network.VirtualNetwork.GetOutput("private_endpoints_Id"));
        return new WorkflowsBackend(null, scheduler);
    }

    /// <summary>
    /// Connects the Worker: the emulator reference locally; in Azure the scheduler's endpoint with the Worker's
    /// user-assigned identity, and Durable Task Data Contributor on the task hub for that identity.
    /// </summary>
    public static IResourceBuilder<T> WithWorkflows<T>(
        this IResourceBuilder<T> worker, WorkflowsBackend backend, IResourceBuilder<AzureUserAssignedIdentityResource>? identity)
        where T : IResourceWithEnvironment, IResourceWithWaitSupport
    {
        ArgumentNullException.ThrowIfNull(backend);
        if (backend.Emulator is { } emulator)
        {
            return worker.WithReference(emulator).WaitFor(emulator);
        }

        if (backend.Azure is not { } scheduler || identity is null)
        {
            return worker;
        }

        scheduler.WithParameter("workerPrincipalId", identity.Resource.PrincipalId);
        return worker.WithEnvironment($"ConnectionStrings__{ConnectionName}", ReferenceExpression.Create(
            $"Endpoint={scheduler.GetOutput("endpoint")};Authentication=ManagedIdentity;ClientID={identity.Resource.ClientId};TaskHub={scheduler.GetOutput("taskHubName")}"));
    }
}
