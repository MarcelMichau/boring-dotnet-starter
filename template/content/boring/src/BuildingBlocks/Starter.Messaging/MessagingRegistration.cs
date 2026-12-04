using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Starter.Messaging;

public static class MessagingRegistration
{
    /// <summary>Registers outbox writing without connecting to Service Bus.</summary>
    public static IServiceCollection AddOutboxMessaging(this IServiceCollection services, IntegrationEventRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(registry);
        services.AddSingleton(registry);
        services.TryAddSingleton(TimeProvider.System);
        if (registry.Modules.Any(module => module.Publications.Count > 0))
        {
            services.TryAddScoped<Outbox>();
        }

        return services;
    }

    /// <summary>Registers the transport-independent dispatcher and the declared handlers.</summary>
    public static IServiceCollection AddIntegrationEventDispatch(this IServiceCollection services, IntegrationEventRegistry registry)
    {
        services.AddOutboxMessaging(registry);
        AddMessagingOptions(services);
        services.TryAddSingleton<IntegrationEventDispatcher>();
        foreach (var consumer in registry.Modules.SelectMany(module => module.Subscriptions).SelectMany(subscription => subscription.Consumers))
        {
            consumer.Register(services);
        }

        return services;
    }

    /// <summary>
    /// The Worker's Service Bus side (design-messaging.md): the Aspire Service Bus client (managed identity in Azure, the
    /// emulator locally), one processor per declared subscription,
    /// and the messaging settings. Only the Worker calls this; the API never talks to Service Bus.
    /// </summary>
    public static IHostApplicationBuilder AddServiceBusMessaging(
        this IHostApplicationBuilder builder, IntegrationEventRegistry registry, string connectionName = "messaging")
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddAzureServiceBusClient(connectionName);
        builder.Services.AddIntegrationEventDispatch(registry);
        builder.Services.AddHostedService<SubscriptionProcessors>();
        return builder;
    }

    /// <summary>
    /// The relay for a module's outbox (in <typeparamref name="TDbContext"/>) to its declared topic.
    /// </summary>
    public static IServiceCollection AddOutboxRelay<TDbContext>(this IServiceCollection services, MessagingDescription description)
        where TDbContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(description);

        services.AddSingleton<IHostedService>(provider => new OutboxRelay<TDbContext>(
            module: description.Topic,
            topic: description.Topic,
            provider.GetRequiredService<Azure.Messaging.ServiceBus.ServiceBusClient>(),
            provider.GetRequiredService<IServiceScopeFactory>(),
            provider.GetRequiredService<IOptions<MessagingOptions>>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<OutboxRelay<TDbContext>>>()));
        return services;
    }

    private static void AddMessagingOptions(IServiceCollection services)
    {
        services.AddOptions<MessagingOptions>().BindConfiguration(MessagingOptions.SectionName).ValidateOnStart();
        services.TryAddSingleton<IValidateOptions<MessagingOptions>, MessagingOptionsValidator>();
    }
}
