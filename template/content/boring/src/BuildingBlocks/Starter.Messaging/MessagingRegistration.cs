using Starter.SharedKernel;
using System.Text.Json.Serialization.Metadata;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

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
    /// The inbox records it as <c>{module}.{subject}</c> (one handler per module and subject), not by class name, so
    /// renaming the handler doesn't make already-handled messages look new.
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
            $"{module}.{TEvent.Subject}",
            typeof(TDbContext),
            (provider, integrationEvent, cancellationToken) =>
                provider.GetRequiredService<THandler>().HandleAsync((TEvent)integrationEvent, cancellationToken)));
        return services;
    }

    /// <summary>
    /// The Worker's Service Bus side (design-messaging.md): the Aspire Service Bus client (managed identity in Azure, the
    /// emulator locally), one processor per subscription registered by <see cref="AddModuleMessaging{TDbContext}"/>,
    /// and the messaging settings. Only the Worker calls this; the API never talks to Service Bus.
    /// </summary>
    public static IHostApplicationBuilder AddServiceBusMessaging(this IHostApplicationBuilder builder, string connectionName = "messaging")
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddAzureServiceBusClient(connectionName);
        AddMessagingOptions(builder.Services);
        Registry(builder.Services); // The Worker can start before any modules are installed.
        builder.Services.TryAddSingleton<IntegrationEventDispatcher>();
        builder.Services.AddHostedService<SubscriptionProcessors>();
        return builder;
    }

    /// <summary>
    /// A module's Worker-side messaging: the relay for its outbox (in <typeparamref name="TDbContext"/>) to its topic,
    /// and processors for the subscriptions in its messaging description.
    /// </summary>
    public static IServiceCollection AddModuleMessaging<TDbContext>(this IServiceCollection services, MessagingDescription description)
        where TDbContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(description);

        AddMessagingOptions(services);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IHostedService>(provider => new OutboxRelay<TDbContext>(
            module: description.Topic,
            topic: description.Topic,
            provider.GetRequiredService<Azure.Messaging.ServiceBus.ServiceBusClient>(),
            provider.GetRequiredService<IServiceScopeFactory>(),
            provider.GetRequiredService<IOptions<MessagingOptions>>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<OutboxRelay<TDbContext>>>()));
        foreach (var subscription in description.Subscriptions)
        {
            services.AddSingleton(subscription);
        }

        return services;
    }

    private static void AddMessagingOptions(IServiceCollection services)
    {
        services.AddOptions<MessagingOptions>().BindConfiguration(MessagingOptions.SectionName).ValidateOnStart();
        services.TryAddSingleton<IValidateOptions<MessagingOptions>, MessagingOptionsValidator>();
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
