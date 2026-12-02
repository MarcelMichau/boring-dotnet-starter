using Microsoft.Extensions.Options;
using Starter.Orders.Domain;
using Starter.Orders.Persistence;
using Starter.SharedKernel;

namespace Starter.Orders.Features.PlaceOrder;

internal union PlaceOrderResult(VersionedOrder, RuleBrokenError);

internal sealed class PlaceOrderHandler(OrdersDbContext db, IOptions<OrdersOptions> options, TimeProvider clock)
{
    public async Task<PlaceOrderResult> HandleAsync(PlaceOrderRequest request, CancellationToken cancellationToken)
    {
        var lines = request.Lines.Select(line => new NewOrderLine(line.Sku, line.Quantity, line.UnitPrice)).ToList();
        switch (Order.Place(request.CustomerReference, request.DeliveryAddress, lines, options.Value.MaxLinesPerOrder, clock.GetUtcNow()))
        {
            case Order order:
                db.Orders.Add(order);
                await db.SaveChangesAsync(cancellationToken);   // order + OrderPlacedV1 outbox row + audit entry, one transaction
                return VersionedOrder.From(order);
            case RuleBrokenError broken:
                return broken;
        }

        throw new System.Diagnostics.UnreachableException();
    }
}
