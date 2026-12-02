using System.Text.Json.Nodes;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Azure;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.DependencyInjection;
using Provisioning = Azure.Provisioning.ServiceBus;

var builder = DistributedApplication.CreateBuilder(args);
var subscriptions = new[] { (Name: "billing", Sessions: true), (Name: "shipping", Sessions: false) };
var filters = subscriptions.ToDictionary(
    subscription => subscription.Name,
    subscription => $"sys.Label IN ('OrderPlacedV1') AND (ReplayTo IS NULL OR ReplayTo = '{subscription.Name}')");

var bus = builder.AddAzureServiceBus("messaging");
var topic = bus.AddServiceBusTopic("orders")
    .WithProperties(resource =>
    {
        resource.RequiresDuplicateDetection = true;
        resource.DuplicateDetectionHistoryTimeWindow = TimeSpan.FromMinutes(1);
    });

foreach (var subscription in subscriptions)
{
    topic.AddServiceBusSubscription(subscription.Name)
        .WithProperties(resource =>
        {
            resource.RequiresSession = subscription.Sessions;
            resource.MaxDeliveryCount = 3;
        });
}

bus.ConfigureInfrastructure(infrastructure =>
{
    var resources = infrastructure.GetProvisionableResources().OfType<Provisioning.ServiceBusSubscription>().ToArray();
    foreach (var subscription in subscriptions)
    {
        var rule = new Provisioning.ServiceBusRule($"{subscription.Name}Filter")
        {
            Parent = resources.Single(resource => resource.BicepIdentifier == subscription.Name),
            Name = "$Default",
            FilterType = Provisioning.ServiceBusFilterType.SqlFilter,
        };
        rule.SqlFilter.SqlExpression = filters[subscription.Name];
        infrastructure.Add(rule);
    }
});

string? emulatorResource = null;
bus.RunAsEmulator(emulator =>
{
    emulatorResource = emulator.Resource.Name;
    emulator.WithConfiguration(config =>
    {
        var orders = config["UserConfig"]!["Namespaces"]![0]!["Topics"]![0]!;
        foreach (var subscription in orders["Subscriptions"]!.AsArray())
        {
            var name = subscription!["Name"]!.GetValue<string>();
            subscription["Rules"] = new JsonArray(new JsonObject
            {
                ["Name"] = "$Default",
                ["Properties"] = new JsonObject
                {
                    ["FilterType"] = "Sql",
                    ["SqlFilter"] = new JsonObject { ["SqlExpression"] = filters[name] },
                },
            });
        }
    });
});

var app = builder.Build();
if (emulatorResource is null)
{
    await app.RunAsync();
    return;
}

using var startup = new CancellationTokenSource(TimeSpan.FromMinutes(6));
try
{
    await app.StartAsync(startup.Token);
    await app.Services.GetRequiredService<ResourceNotificationService>()
        .WaitForResourceHealthyAsync(emulatorResource, WaitBehavior.StopOnResourceUnavailable, startup.Token);
    var connection = await ((IResourceWithConnectionString)bus.Resource).GetConnectionStringAsync(startup.Token)
        ?? throw new InvalidOperationException("Missing emulator connection string.");
    await using var client = new ServiceBusClient(connection);
    await Probe.RunAsync(client);
}
finally
{
    using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    await app.StopAsync(shutdown.Token);
    await app.DisposeAsync();
}
