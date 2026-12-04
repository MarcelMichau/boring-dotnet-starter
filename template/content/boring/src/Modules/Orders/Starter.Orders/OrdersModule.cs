using Microsoft.AspNetCore.Builder;
//#if (workflows)
using Microsoft.DurableTask;
//#endif
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Starter.Messaging;
using Starter.Modularity.Configuration;
using Starter.Modularity.Persistence;
using Starter.Orders.Contracts;
using Starter.Orders.Contracts.IntegrationEvents;
using Starter.Orders.Domain;
using Starter.Orders.Domain.Events;
using Starter.Orders.Features;
using Starter.Orders.Features.CancelOrder;
using Starter.Orders.Features.ExpediteOrder;
using Starter.Orders.Features.GetOrder;
using Starter.Orders.Features.GetOrderAudit;
using Starter.Orders.Features.PlaceOrder;
using Starter.Modularity.Jobs;
using Starter.Orders.IntegrationEvents.Consuming;
using Starter.Orders.IntegrationEvents.Publishing;
using Starter.Orders.Jobs;
using Starter.Orders.Persistence;
//#if (workflows)
using Starter.Orders.Workflows;
//#endif

namespace Starter.Orders;

/// <summary>
/// The Orders module's entry point: the only public type (rule 6). Each host registers it explicitly with one line
/// (rule 10): <c>builder.AddOrders()</c> + <c>api.MapOrders()</c> in the API, <c>builder.AddOrdersWorker()</c> in the
/// Worker and <c>builder.AddOrdersMigrations()</c> in the MigrationService.
/// </summary>
public static class OrdersModule
{
    /// <summary>The module's name: its SQL schema, Service Bus topic and subscription name.</summary>
    public const string Name = OrdersDbContext.Schema;

    /// <summary>Topic <c>orders</c>; Orders consumes its own <see cref="OrderPlacedV1"/> on <c>orders/orders</c>.</summary>
    public static MessagingDescription Messaging { get; } = new(
        Topic: Name,
        Subscriptions: [new SubscriptionDescription(Topic: Name, Name: Name, Subjects: [OrderPlacedV1.Subject])]);

    /// <summary>The module's jobs: the AppHost declares a Container Apps Job for each, the Worker runs them.</summary>
    public static IReadOnlyList<JobDescription> Jobs { get; } =
    [
        new(ExpireUnpaidOrdersJob.Name, Schedule: "15 * * * *", JobAccess.Database),
    ];

    /// <summary>The API's registration: endpoints' handlers, options, persistence, outbox publishing.</summary>
    public static IHostApplicationBuilder AddOrders(this IHostApplicationBuilder builder)
    {
        AddCore(builder);
        builder.Services.AddScoped<PlaceOrderHandler>();
        builder.Services.AddScoped<GetOrderHandler>();
        builder.Services.AddScoped<CancelOrderHandler>();
        builder.Services.AddScoped<ExpediteOrderHandler>();
        builder.Services.AddScoped<GetOrderAuditHandler>();
        builder.AddRuntimeOptions<OrdersRuntimeOptions, OrdersRuntimeOptionsValidator>(OrdersRuntimeOptions.SectionName);

        // Built-in validation: this call lets the validation source generator emit metadata for this assembly's
        // request types (the documented cross-assembly registration).
        builder.Services.AddValidation();
        builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.TypeInfoResolverChain.Insert(0, OrdersJsonContext.Default));
        return builder;
    }

    /// <summary>Maps <c>/orders</c> into the versioned API group.</summary>
    public static IEndpointRouteBuilder MapOrders(this IEndpointRouteBuilder api)
    {
        var orders = api.MapGroup("/orders").WithTags("Orders");
        PlaceOrderEndpoint.Map(orders);
        GetOrderEndpoint.Map(orders);
        CancelOrderEndpoint.Map(orders);
        ExpediteOrderEndpoint.Map(orders);
        GetOrderAuditEndpoint.Map(orders);
        return api;
    }

    /// <summary>The Worker's registration: persistence, the outbox relay, the subscriptions and their consumers.</summary>
    public static IHostApplicationBuilder AddOrdersWorker(this IHostApplicationBuilder builder)
    {
        AddCore(builder);
        builder.Services.AddModuleMessaging<OrdersDbContext>(Messaging);
        builder.Services.AddIntegrationEventHandler<OrderPlacedV1, OrderPlacedConsumer, OrdersDbContext>(Name);
        //#if (workflows)
        builder.Services.AddScoped<IDomainEventHandler<OrderConfirmed>, StartFulfilmentWhenConfirmed>();
        //#endif
        return builder;
    }

    /// <summary>The Worker's job host: the named job from <see cref="Jobs"/> and what it needs.</summary>
    public static IHostApplicationBuilder AddOrdersJob(this IHostApplicationBuilder builder, string name)
    {
        AddCore(builder);
        switch (name)
        {
            case ExpireUnpaidOrdersJob.Name:
                builder.Services.AddJob<ExpireUnpaidOrdersJob>(name);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, "Orders has no job with this name.");
        }

        return builder;
    }

    //#if (workflows)
    /// <summary>The Worker's Durable Task registration: the fulfilment workflow and its activity.</summary>
    public static DurableTaskRegistry AddOrdersWorkflows(this DurableTaskRegistry workflows)
    {
        ArgumentNullException.ThrowIfNull(workflows);
        return workflows.AddOrchestrator<FulfilOrderOrchestration>().AddActivity<ShipOrderActivity>();
    }

    //#endif
    /// <summary>The MigrationService's registration: the <c>orders</c> schema's migrations.</summary>
    public static IHostApplicationBuilder AddOrdersMigrations(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddModuleDbContext<OrdersDbContext>(OrdersDbContext.Schema);
        builder.AddMigrations<OrdersDbContext>();
        return builder;
    }

    private static void AddCore(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddOptions<OrdersOptions>().BindConfiguration(OrdersOptions.SectionName).ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<OrdersOptions>, OrdersOptionsValidator>();
        builder.AddModuleDbContext<OrdersDbContext>(OrdersDbContext.Schema);
        builder.Services.AddIntegrationEvent(OrdersIntegrationEventsJsonContext.Default.OrderPlacedV1);
        builder.Services.AddScoped<IDomainEventHandler<OrderPlaced>, OrderPlacedPublisher>();
        builder.Services.AddScoped<IOrdersModule, OrdersQueries>();
    }

    private sealed class OrdersQueries(OrdersDbContext db) : IOrdersModule
    {
        public async Task<OrderSummary?> FindOrderAsync(Guid orderId, CancellationToken cancellationToken) =>
            await db.Orders.AsNoTracking().Where(order => order.Id == new OrderId(orderId)).SingleOrDefaultAsync(cancellationToken) is { } order
                ? new OrderSummary(order.Id.Value, order.Status.ToString(), order.Total)
                : null;
    }
}
