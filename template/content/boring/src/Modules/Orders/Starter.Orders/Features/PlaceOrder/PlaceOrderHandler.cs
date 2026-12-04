using Microsoft.Extensions.Options;
using Starter.Modularity.Configuration;
using Starter.Orders.Domain;
using Starter.Orders.Persistence;
using Starter.SharedKernel;

namespace Starter.Orders.Features.PlaceOrder;

internal union PlaceOrderResult(VersionedOrder, RuleBrokenError);

internal sealed class PlaceOrderHandler(
    OrdersDbContext db, IOptions<OrdersOptions> options, IRuntimeOptions<OrdersRuntimeOptions> runtimeOptions, TimeProvider clock)
{
    public async Task<PlaceOrderResult> HandleAsync(PlaceOrderRequest request, CancellationToken cancellationToken)
    {
        var lines = request.Lines.Select(line => new NewOrderLine(line.Sku, line.Quantity, line.UnitPrice)).ToList();
        var freeDeliveryThreshold = runtimeOptions.CurrentValue.FreeDeliveryThreshold;   // read once: one value per request
        return Order.Place(request.CustomerReference, request.DeliveryAddress, lines, options.Value.MaxLinesPerOrder, freeDeliveryThreshold, clock.GetUtcNow()) switch
        {
            Order order => await SaveAsync(order, cancellationToken),
            RuleBrokenError broken => broken,
        };
    }

    private async Task<VersionedOrder> SaveAsync(Order order, CancellationToken cancellationToken)
    {
        db.Orders.Add(order);
        await db.SaveChangesAsync(cancellationToken);   // order + OrderPlacedV1 outbox row + audit entry, one transaction
        return VersionedOrder.From(order);
    }
}
