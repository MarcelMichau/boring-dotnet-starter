using Microsoft.AspNetCore.Builder;
//#if (workflows)
using Microsoft.DurableTask;
//#endif
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Starter.Messaging;
using Starter.Modularity;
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

public sealed class OrdersModule : IModule
{
    public string Name => OrdersDbContext.Schema;

    public MessagingDescription Messaging { get; } = new(
        Topic: OrdersDbContext.Schema,
        Publications: [PublishedIntegrationEvent.For(OrdersIntegrationEventsJsonContext.Default.OrderPlacedV1)],
        Subscriptions:
        [
            new SubscriptionDescription(Topic: OrdersDbContext.Schema, Name: OrdersDbContext.Schema,
                Consumers: [IntegrationEventConsumer.For<OrderPlacedV1, OrderPlacedConsumer, OrdersDbContext>()]),
        ]);

    public IReadOnlyList<string> Permissions => OrdersPermissions.All;

    public IReadOnlyList<string> UserRoles => OrdersRoles.All;

    public IReadOnlyList<JobDescription> Jobs { get; } =
    [
        JobDescription.For<ExpireUnpaidOrdersJob>(ExpireUnpaidOrdersJob.Name, "15 * * * *", JobAccess.Database, AddCore),
    ];

    public void AddApi(IHostApplicationBuilder builder)
    {
        AddCore(builder);
        builder.Services.AddScoped<PlaceOrderHandler>();
        builder.Services.AddScoped<GetOrderHandler>();
        builder.Services.AddScoped<CancelOrderHandler>();
        builder.Services.AddScoped<ExpediteOrderHandler>();
        builder.Services.AddScoped<GetOrderAuditHandler>();
        builder.AddRuntimeOptions<OrdersRuntimeOptions, OrdersRuntimeOptionsValidator>(
            OrdersRuntimeOptions.SectionName, static (section, options) => section.Bind(options));

        builder.Services.AddValidation();
        builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.TypeInfoResolverChain.Insert(0, OrdersJsonContext.Default));
    }

    public void MapApi(IEndpointRouteBuilder api)
    {
        var orders = api.MapGroup("/orders").WithTags("Orders");
        PlaceOrderEndpoint.Map(orders);
        GetOrderEndpoint.Map(orders);
        CancelOrderEndpoint.Map(orders);
        ExpediteOrderEndpoint.Map(orders);
        GetOrderAuditEndpoint.Map(orders);
    }

    public void AddWorker(IHostApplicationBuilder builder)
    {
        AddCore(builder);
        builder.Services.AddOutboxRelay<OrdersDbContext>(Messaging);
        //#if (workflows)
        builder.Services.AddDomainEventHandler<OrderConfirmed, StartFulfilmentWhenConfirmed>();
        //#endif
    }

    //#if (workflows)
    public void AddWorkflows(DurableTaskRegistry workflows)
    {
        ArgumentNullException.ThrowIfNull(workflows);
        workflows.AddOrchestrator<FulfilOrderOrchestration>().AddActivity<ShipOrderActivity>();
    }

    //#endif
    public void AddMigrations(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddModuleDbContext<OrdersDbContext>(OrdersDbContext.Schema);
        builder.AddMigrations<OrdersDbContext>();
    }

    private static void AddCore(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddOptions<OrdersOptions>().BindConfiguration(OrdersOptions.SectionName).ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<OrdersOptions>, OrdersOptionsValidator>();
        builder.AddModuleDbContext<OrdersDbContext>(OrdersDbContext.Schema);
        builder.Services.AddDomainEventHandler<OrderPlaced, OrderPlacedPublisher>();
        builder.Services.AddScoped<IOrdersModule, OrdersQueries>();
    }

    private sealed class OrdersQueries(OrdersDbContext db) : IOrdersModule
    {
        public async Task<OrderSummary?> FindOrderAsync(Guid orderId, CancellationToken cancellationToken) =>
            await db.Orders.AsNoTracking().Where(candidate => candidate.Id == new OrderId(orderId)).SingleOrDefaultAsync(cancellationToken) is { } order
                ? new OrderSummary(order.Id.Value, order.Status.ToString(), order.Total)
                : null;
    }
}
