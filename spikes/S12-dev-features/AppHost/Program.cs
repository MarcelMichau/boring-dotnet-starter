using Aspire.Hosting.Azure;
using Azure.Provisioning;
using Azure.Provisioning.AppContainers;
using Azure.Provisioning.ApplicationInsights;
using Azure.Provisioning.Expressions;

// S10 (KEDA with managed identity), S12 (Entra-only Application Insights, an alert), S13 (Durable Task Scheduler in
// Azure, emulator locally) and S15 (Azure Monitor dashboard with Grafana), on one dev-shaped deployment.
var builder = DistributedApplication.CreateBuilder(args);

if (!builder.ExecutionContext.IsPublishMode)
{
    // Local (S13): Service Bus and Durable Task Scheduler emulators only.
    var localBus = builder.AddAzureServiceBus("messaging").RunAsEmulator();
    var localTopic = localBus.AddServiceBusTopic("events");
    localTopic.AddServiceBusSubscription("a");
    localTopic.AddServiceBusSubscription("b");
#pragma warning disable ASPIREDURABLETASK001
    var scheduler = builder.AddDurableTaskScheduler("scheduler").RunAsEmulator();
    var localHub = scheduler.AddTaskHub("hub").WithTaskHubName("hub");
#pragma warning restore ASPIREDURABLETASK001
    builder.AddDotnetProject("worker", "../Worker/S12.Worker.csproj").WithReference(localBus).WithReference(localHub).WaitFor(localBus).WaitFor(localHub);
    builder.AddDotnetProject("sender", "../Worker/S12.Worker.csproj").WithArgs("send", "20").WithReference(localBus).WithExplicitStart();
    builder.Build().Run();
    return;
}

var logs = builder.AddAzureLogAnalyticsWorkspace("logs");
var insights = builder.AddAzureApplicationInsights("insights")
    .WithLogAnalyticsWorkspace(logs)
    .ConfigureInfrastructure(infra =>
        infra.GetProvisionableResources().OfType<ApplicationInsightsComponent>().Single().IsDisableLocalAuth = true);

builder.AddAzureContainerAppEnvironment("s12-env").WithAzureLogAnalyticsWorkspace(logs).WithDashboard(false);

var bus = builder.AddAzureServiceBus("messaging");
var topic = bus.AddServiceBusTopic("events");
topic.AddServiceBusSubscription("a");
topic.AddServiceBusSubscription("b");

var config = builder.AddAzureAppConfiguration("config");   // diagnostic categories (Audit) only

var workerIdentity = builder.AddAzureUserAssignedIdentity("worker-identity");
var senderIdentity = builder.AddAzureUserAssignedIdentity("sender-identity");

// Aspire has no WithRoleAssignments for Application Insights: add Monitoring Metrics Publisher in its own module.
insights.ConfigureInfrastructure(infra =>
{
    var component = infra.GetProvisionableResources().OfType<ApplicationInsightsComponent>().Single();
    foreach (var identity in new[] { workerIdentity, senderIdentity })
    {
        var principal = identity.Resource.PrincipalId.AsProvisioningParameter(infra, $"{identity.Resource.Name.Replace("-", "_")}_principalId");
        infra.Add(component.CreateRoleAssignment(ApplicationInsightsBuiltInRole.MonitoringMetricsPublisher,
            Azure.Provisioning.Authorization.RoleManagementPrincipalType.ServicePrincipal, principal, identity.Resource.Name.Replace("-", "_")));
    }
});

var worker = builder.AddDotnetProject("worker", "../Worker/S12.Worker.csproj")
    .WithReference(bus)
    .WithReference(insights)
    .WaitFor(bus);

var sender = builder.AddDotnetProject("sender", "../Worker/S12.Worker.csproj")
    .WithArgs("send", "300")
    .WithReference(bus)
    .WithReference(insights)
    .WithExplicitStart();

{
    // Durable Task Scheduler: Aspire's integration doesn't publish (emulator / existing only), so Bicep.
    var dts = builder.AddBicepTemplate("dts", "Bicep/dts.bicep")
        .WithParameter("principalId", workerIdentity.Resource.PrincipalId)
        .WithParameter("roleDefinitionId", builder.Configuration["Spike:DtsRole"] ?? "80d0d6b0-f522-40a4-8886-a5a11720c375");   // Durable Task Worker
    worker.WithEnvironment("Dts__ConnectionString",
        ReferenceExpression.Create($"Endpoint={dts.GetOutput("endpoint")};Authentication=ManagedIdentity;ClientID={workerIdentity.Resource.ClientId};TaskHub=hub"));

    sender.WithAzureUserAssignedIdentity(senderIdentity)
        .WithRoleAssignments(bus, Azure.Provisioning.ServiceBus.ServiceBusBuiltInRole.AzureServiceBusDataSender)
        .PublishAsAzureContainerAppJob();

    builder.AddDotnetProject("logtest", "../Worker/S12.Worker.csproj")
        .WithArgs("logtest", "azure")
        .WithReference(bus)
        .WithReference(insights)
        .WithAzureUserAssignedIdentity(senderIdentity)
        .PublishAsAzureContainerAppJob();

    builder.AddDotnetProject("failing-job", "../Worker/S12.Worker.csproj")
        .WithArgs("fail")
        .PublishAsScheduledAzureContainerAppJob("*/10 * * * *", (_, job) => job.Configuration.ReplicaRetryLimit = 0);

    var dashboardJson = File.ReadAllText(Path.Combine(builder.AppHostDirectory, "Bicep", "overview.json"));
    builder.AddBicepTemplate("dashboard", "Bicep/dashboard.bicep")
        .WithParameter("name", "spike-overview")
        .WithParameter("definition", dashboardJson)
        .WithParameter("appInsightsId", insights.GetOutput("id"));

    builder.AddBicepTemplate("alerts", "Bicep/alerts.bicep")
        .WithParameter("appInsightsId", insights.GetOutput("id"));
}

worker.WithAzureUserAssignedIdentity(workerIdentity)
    .WithRoleAssignments(bus, Azure.Provisioning.ServiceBus.ServiceBusBuiltInRole.AzureServiceBusDataReceiver)
    .PublishAsAzureContainerApp((infra, app) =>
    {
        app.Template.Scale.MinReplicas = 1;
        app.Template.Scale.MaxReplicas = 5;
        var ns = bus.Resource.NameOutputReference.AsProvisioningParameter(infra);
        var identityId = workerIdentity.Resource.Id.AsProvisioningParameter(infra);
        foreach (var subscription in new[] { "a", "b" })
        {
            app.Template.Scale.Rules.Add(new ContainerAppScaleRule
            {
                Name = $"sb-events-{subscription}",
                Custom = new ContainerAppCustomScaleRule
                {
                    CustomScaleRuleType = "azure-servicebus",
                    Metadata =
                    {
                        ["namespace"] = ns,
                        ["topicName"] = "events",
                        ["subscriptionName"] = subscription,
                        ["messageCount"] = "10",
                    },
                    Identity = identityId,
                },
            });
        }
    });

builder.Build().Run();
