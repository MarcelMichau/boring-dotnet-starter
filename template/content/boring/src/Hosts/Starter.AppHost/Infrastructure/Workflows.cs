using Aspire.Hosting.Azure;

namespace Starter.AppHost.Infrastructure;

internal sealed record WorkflowsBackend(
    IResourceBuilder<IResourceWithConnectionString>? Emulator,
    IResourceBuilder<AzureBicepResource>? Azure);

internal static class Workflows
{
    private const string ConnectionName = "workflows";

    public static WorkflowsBackend AddWorkflows(this IDistributedApplicationBuilder builder, EnvironmentProfile profile, Network? network)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (network is null)
        {
#pragma warning disable ASPIREDURABLETASK001
            var hub = builder.AddDurableTaskScheduler("scheduler")
                .RunAsEmulator()
                .AddTaskHub(ConnectionName)
                .WithTaskHubName(ConnectionName);
#pragma warning restore ASPIREDURABLETASK001
            return new WorkflowsBackend(builder.CreateResourceBuilder<IResourceWithConnectionString>(hub.Resource), null);
        }

        var names = profile.AzureNames!;
        var schedulerName = names.Issue("Microsoft.DurableTask/schedulers", ConnectionName, AzureNames.DurableTaskScheduler);
        var scheduler = builder.AddBicepTemplate(ConnectionName, "Infrastructure/Bicep/workflows.bicep")
            .WithParameter("schedulerNamePrefix", schedulerName.Prefix)
            .WithParameter("schedulerSuffixLength", schedulerName.SuffixLength.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .WithParameter("privateEndpointName", names.Issue("Microsoft.Network/privateEndpoints", ConnectionName, AzureNames.PrivateEndpoint, ConnectionName).Prefix)
            .WithParameter("taskHubName", ConnectionName)
            .WithParameter("capacityUnits", profile.DtsCapacityUnits.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .WithParameter("vnetId", network.VirtualNetwork.GetOutput("id"))
            .WithParameter("privateEndpointSubnetId", network.VirtualNetwork.GetOutput("private_endpoints_Id"));
        return new WorkflowsBackend(null, scheduler);
    }

    public static void WithWorkflows<T>(
        this IResourceBuilder<T> worker, WorkflowsBackend backend, IResourceBuilder<AzureUserAssignedIdentityResource>? identity)
        where T : IResourceWithEnvironment, IResourceWithWaitSupport
    {
        ArgumentNullException.ThrowIfNull(backend);
        if (backend.Emulator is { } emulator)
        {
            worker.WithReference(emulator).WaitFor(emulator);
            return;
        }

        if (backend.Azure is not { } scheduler || identity is null)
        {
            return;
        }

        scheduler.WithParameter("workerPrincipalId", identity.Resource.PrincipalId);
        worker.WithEnvironment($"ConnectionStrings__{ConnectionName}", ReferenceExpression.Create(
            $"Endpoint={scheduler.GetOutput("endpoint")};Authentication=ManagedIdentity;ClientID={identity.Resource.ClientId};TaskHub={scheduler.GetOutput("taskHubName")}"));
    }
}
