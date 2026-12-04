using System.Text.Json.Serialization.Metadata;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Starter.SharedKernel;

namespace Starter.Messaging;

/// <summary>
/// A module's static messaging description: the topic it publishes to and the subscriptions it consumes. The AppHost
/// declares the Service Bus topology from these (emulator locally, Azure in dev/prod), the Worker starts one processor
/// per subscription, and publishers and consumers share the declared JSON metadata (design-messaging.md).
/// </summary>
/// <param name="Topic">The module's own topic; it is the only publisher to it.</param>
/// <param name="Publications">The event contracts it publishes, with source-generated JSON metadata.</param>
/// <param name="Subscriptions">The subscriptions this module consumes, on its own or other modules' topics.</param>
public sealed record MessagingDescription(
    string Topic, IReadOnlyList<PublishedIntegrationEvent> Publications, IReadOnlyList<SubscriptionDescription> Subscriptions);

/// <summary>A published event declared by the module that owns its topic.</summary>
public sealed class PublishedIntegrationEvent
{
    private PublishedIntegrationEvent(string subject, JsonTypeInfo json)
    {
        Subject = subject;
        Json = json;
    }

    public string Subject { get; }
    internal JsonTypeInfo Json { get; }

    public static PublishedIntegrationEvent For<TEvent>(JsonTypeInfo<TEvent> json) where TEvent : IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(json);
        return new(TEvent.Subject, json);
    }
}

/// <summary>A typed handler and the database context that commits its change with the inbox row.</summary>
public sealed class IntegrationEventConsumer
{
    private IntegrationEventConsumer(
        string subject, Type eventType, Type handlerType, Type dbContextType,
        Action<IServiceCollection> register,
        Func<IServiceProvider, object, CancellationToken, Task<HandleResult>> invoke)
    {
        Subject = subject;
        EventType = eventType;
        HandlerType = handlerType;
        DbContextType = dbContextType;
        Register = register;
        Invoke = invoke;
    }

    public string Subject { get; }
    public Type EventType { get; }
    public Type HandlerType { get; }
    internal Type DbContextType { get; }
    internal Action<IServiceCollection> Register { get; }
    internal Func<IServiceProvider, object, CancellationToken, Task<HandleResult>> Invoke { get; }

    public static IntegrationEventConsumer For<TEvent, THandler, TDbContext>()
        where TEvent : IIntegrationEvent
        where THandler : class, IIntegrationEventHandler<TEvent>
        where TDbContext : DbContext =>
        new(TEvent.Subject, typeof(TEvent), typeof(THandler), typeof(TDbContext),
            static services => services.TryAddScoped<THandler>(),
            static (provider, integrationEvent, cancellationToken) =>
                provider.GetRequiredService<THandler>().HandleAsync((TEvent)integrationEvent, cancellationToken));
}

/// <summary>One consuming module's subscription on a topic.</summary>
/// <param name="Topic">The publishing module's topic.</param>
/// <param name="Name">The broker's subscription name, also used to target replays.</param>
/// <param name="Consumers">The typed handlers this subscription receives messages for.</param>
/// <param name="Ordered">Opt-in ordering: a session-enabled subscription.</param>
public sealed record SubscriptionDescription(string Topic, string Name, IReadOnlyList<IntegrationEventConsumer> Consumers, bool Ordered = false)
{
    private static string Quote(string value) => $"'{value.Replace("'", "''", StringComparison.Ordinal)}'";

    /// <summary>
    /// The subscription's SQL filter: the subjects this module handles (<c>sys.Label</c> is the broker name for
    /// <c>ServiceBusMessage.Subject</c>), and replays addressed to this module only. A subscription with no subjects
    /// matches nothing. One expression, shared by the emulator configuration and the Azure provisioning (S07).
    /// </summary>
    public string SqlFilter => Consumers.Count == 0
        ? "1 = 0"
        : $"sys.Label IN ({string.Join(", ", Consumers.Select(consumer => Quote(consumer.Subject)))}) AND (ReplayTo IS NULL OR ReplayTo = {Quote(Name)})";
}
