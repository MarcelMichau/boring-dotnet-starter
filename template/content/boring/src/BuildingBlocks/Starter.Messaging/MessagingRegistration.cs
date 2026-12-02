using System.Text.Json.Serialization.Metadata;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Starter.Messaging;

public static class MessagingRegistration
{
    /// <summary>Registers an integration event type with its source-generated JSON metadata (publisher and consumers).</summary>
    public static IServiceCollection AddIntegrationEvent<TEvent>(this IServiceCollection services, JsonTypeInfo<TEvent> jsonTypeInfo)
        where TEvent : IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(services);
        Registry(services).AddEvent(jsonTypeInfo);
        services.TryAddScoped<Outbox>();
        return services;
    }

    /// <summary>
    /// Registers a consuming module's handler. Its change and the inbox row commit in <typeparamref name="TDbContext"/>.
    /// </summary>
    public static IServiceCollection AddIntegrationEventHandler<TEvent, THandler, TDbContext>(this IServiceCollection services, string module)
        where TEvent : IIntegrationEvent
        where THandler : class, IIntegrationEventHandler<TEvent>
        where TDbContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddScoped<THandler>();
        services.TryAddSingleton<IntegrationEventDispatcher>();
        Registry(services).AddHandler(new HandlerRegistration(
            module,
            TEvent.Subject,
            typeof(TEvent),
            $"{module}.{typeof(THandler).Name}",
            typeof(TDbContext),
            (provider, integrationEvent, cancellationToken) =>
                provider.GetRequiredService<THandler>().HandleAsync((TEvent)integrationEvent, cancellationToken)));
        return services;
    }

    private static IntegrationEventRegistry Registry(IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        if (services.FirstOrDefault(d => d.ServiceType == typeof(IntegrationEventRegistry))?.ImplementationInstance is IntegrationEventRegistry existing)
        {
            return existing;
        }

        var registry = new IntegrationEventRegistry();
        services.AddSingleton(registry);
        return registry;
    }
}
