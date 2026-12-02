using Microsoft.EntityFrameworkCore;
using Starter.Modularity;
using Starter.Orders.Domain;
using Starter.Orders.Persistence;
using Starter.SharedKernel;

namespace Starter.Orders.Features.CancelOrder;

internal union CancelOrderResult(VersionedOrder, NotFoundError, ConflictError, PreconditionFailedError);

internal sealed class CancelOrderHandler(OrdersDbContext db, TimeProvider clock)
{
    public async Task<CancelOrderResult> HandleAsync(CancelOrder command, CancellationToken cancellationToken)
    {
        var id = command.OrderId.ToString();
        var order = await db.Orders.SingleOrDefaultAsync(o => o.Id == new OrderId(command.OrderId), cancellationToken);
        if (order is null)
        {
            return new NotFoundError("order", id);
        }

        if (!command.IfMatch.Matches(order))
        {
            return new PreconditionFailedError("order", id);
        }

        db.UseExpectedVersion(order, command.IfMatch);   // a change between this read and the save → 412 too

        if (order.Cancel(command.Reason, clock.GetUtcNow()) is ConflictError conflict)
        {
            return conflict;
        }

        if (await db.TrySaveChangesAsync("order", id, cancellationToken) is { } stale)
        {
            return stale;
        }

        return VersionedOrder.From(order);
    }
}
