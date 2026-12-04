using System.Text.Json.Nodes;
using Aspire.Hosting.Azure;
using Starter.Messaging;
using Provisioning = Azure.Provisioning.ServiceBus;

namespace Starter.AppHost.Infrastructure;

internal static class Messaging
{
    /// <summary>The connection name the Worker's Service Bus client reads.</summary>
    public const string ServiceBusName = "messaging";

    /// <summary>
    /// The Service Bus namespace and its topology, declared once from each module's messaging description, for the
    /// emulator (locally, system tests) and Azure alike (design-messaging.md). One topic per module, one subscription
    /// per consuming module with a SQL filter on the subjects it handles.
    /// Gap filled (S07): Aspire 17's subscription rule model has no SQL expression, so the same filter string is added
    /// through the emulator's <c>WithConfiguration</c> callback and through <c>ConfigureInfrastructure</c> for Azure.
    /// Dev: Standard, public endpoint, local auth off. Prod: a private endpoint, which makes Aspire choose Premium
    /// (zone-redundant by default).
    /// </summary>
    public static IResourceBuilder<AzureServiceBusResource> AddMessaging(
        this IDistributedApplicationBuilder builder, EnvironmentProfile profile, Network? network, IReadOnlyList<MessagingDescription> modules)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(modules);

        var bus = builder.AddAzureServiceBus(ServiceBusName);
        var subscriptions = modules.SelectMany(module => module.Subscriptions).ToList();

        var topics = new Dictionary<string, IResourceBuilder<AzureServiceBusTopicResource>>(StringComparer.Ordinal);
        foreach (var module in modules)
        {
            topics[module.Topic] = bus.AddServiceBusTopic(TopicResourceName(module.Topic), module.Topic)
                .WithProperties(topic =>
                {
                    // A relay crash between send and marking the row sent resends it; duplicate detection drops it.
                    topic.RequiresDuplicateDetection = true;
                    topic.DuplicateDetectionHistoryTimeWindow = TimeSpan.FromMinutes(10);
                });
        }

        foreach (var subscription in subscriptions)
        {
            if (!topics.TryGetValue(subscription.Topic, out var topic))
            {
                throw new InvalidOperationException(
                    $"Subscription '{subscription.Name}' is on topic '{subscription.Topic}', which no registered module publishes. List the publishing module in ModuleCatalog.All.");
            }

            topic.AddServiceBusSubscription(SubscriptionResourceName(subscription), subscription.Name)
                .WithProperties(resource =>
                {
                    resource.MaxDeliveryCount = 10;
                    resource.LockDuration = TimeSpan.FromMinutes(1);
                    resource.RequiresSession = subscription.Ordered;
                });
        }

        bus.ConfigureInfrastructure(infra =>
        {
            infra.GetProvisionableResources().OfType<Provisioning.ServiceBusNamespace>().Single().MinimumTlsVersion =
                Provisioning.ServiceBusMinimumTlsVersion.Tls1_2;   // PSRule Azure.ServiceBus.MinTLS

            var provisioned = infra.GetProvisionableResources().OfType<Provisioning.ServiceBusSubscription>().ToList();
            foreach (var subscription in subscriptions)
            {
                var identifier = Azure.Provisioning.Infrastructure.NormalizeBicepIdentifier(SubscriptionResourceName(subscription));
                var parent = provisioned.Single(resource => resource.BicepIdentifier == identifier);
                parent.DeadLetteringOnFilterEvaluationExceptions = true;   // not in Aspire's subscription model
                var rule = new Provisioning.ServiceBusRule($"{identifier}_filter")
                {
                    Parent = parent,
                    Name = "$Default",   // replaces the match-everything default rule
                    FilterType = Provisioning.ServiceBusFilterType.SqlFilter,
                };
                rule.SqlFilter.SqlExpression = subscription.SqlFilter;
                infra.Add(rule);
            }
        });

        bus.RunAsEmulator(emulator => emulator.WithConfiguration(config =>
        {
            foreach (var topic in config["UserConfig"]!["Namespaces"]![0]!["Topics"]?.AsArray() ?? [])
            {
                // The emulator refuses duplicate detection windows over 5 minutes; Azure keeps the design's 10.
                topic!["Properties"]!["DuplicateDetectionHistoryTimeWindow"] = "PT5M";

                // The emulator refuses a topic without subscriptions ("At least one subscription required per topic"),
                // which a new module's topic is until something subscribes. Locally it gets one that matches nothing;
                // Azure keeps none.
                if (topic["Subscriptions"] is not JsonArray { Count: > 0 })
                {
                    topic["Subscriptions"] = new JsonArray(new JsonObject
                    {
                        ["Name"] = NoSubscribers,
                        ["Properties"] = new JsonObject
                        {
                            ["DeadLetteringOnMessageExpiration"] = false,
                            ["DefaultMessageTimeToLive"] = "PT1H",
                            ["LockDuration"] = "PT1M",
                            ["MaxDeliveryCount"] = 1,
                            ["ForwardDeadLetteredMessagesTo"] = "",
                            ["ForwardTo"] = "",
                            ["RequiresSession"] = false,
                        },
                        ["Rules"] = new JsonArray(new JsonObject
                        {
                            ["Name"] = "$Default",
                            ["Properties"] = new JsonObject
                            {
                                ["FilterType"] = "Sql",
                                ["SqlFilter"] = new JsonObject { ["SqlExpression"] = "1=0" },
                            },
                        }),
                    });
                    continue;
                }

                foreach (var node in topic!["Subscriptions"]?.AsArray() ?? [])
                {
                    var subscription = subscriptions.Single(s =>
                        s.Topic == topic["Name"]!.GetValue<string>() && s.Name == node!["Name"]!.GetValue<string>());
                    node!["Rules"] = new JsonArray(new JsonObject
                    {
                        ["Name"] = "$Default",
                        ["Properties"] = new JsonObject
                        {
                            ["FilterType"] = "Sql",
                            ["SqlFilter"] = new JsonObject { ["SqlExpression"] = subscription.SqlFilter },
                        },
                    });
                }
            }
        }));

        if (network is not null && profile.ServiceBusPrivate)
        {
            network.PrivateEndpoints.AddPrivateEndpoint(bus);
        }

        return bus;
    }

    /// <summary>The emulator-only subscription of a topic nothing subscribes to yet (it matches no message).</summary>
    private const string NoSubscribers = "no-subscribers";

    // Resource names must be unique across the model; a module's own subscription shares its topic's name.
    private static string TopicResourceName(string topic) => $"{topic}-topic";

    private static string SubscriptionResourceName(SubscriptionDescription subscription) => $"{subscription.Topic}-{subscription.Name}-sub";
}
