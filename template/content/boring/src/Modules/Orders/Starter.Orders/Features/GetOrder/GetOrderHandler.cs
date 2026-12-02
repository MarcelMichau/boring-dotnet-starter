using Microsoft.EntityFrameworkCore;
using Starter.Modularity;
using Starter.Orders.Domain;
using Starter.Orders.Persistence;
using Starter.SharedKernel;

namespace Starter.Orders.Features.GetOrder;

internal union GetOrderResult(VersionedOrder, NotFoundError);

internal sealed class GetOrderHandler(OrdersDbContext db)
{
    public async Task<GetOrderResult> HandleAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Orders.AsNoTracking().SingleOrDefaultAsync(order => order.Id == new OrderId(id), cancellationToken) is { } order
            ? VersionedOrder.From(order)
            : new NotFoundError("order", id.ToString());
}
