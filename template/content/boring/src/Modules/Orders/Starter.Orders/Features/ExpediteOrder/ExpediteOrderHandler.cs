using Microsoft.EntityFrameworkCore;
using Starter.Modularity;
using Starter.Orders.Domain;
using Starter.Orders.Domain.Events;
using Starter.Orders.Persistence;
using Starter.SharedKernel;

namespace Starter.Orders.Features.ExpediteOrder;

internal sealed record ExpediteOrder(Guid OrderId, IfMatch IfMatch);

internal union ExpediteOrderResult(VersionedOrder, NotFoundError, ConflictError, PreconditionFailedError);

internal sealed class ExpediteOrderHandler(OrdersDbContext db, TimeProvider clock)
{
    public async Task<ExpediteOrderResult> HandleAsync(ExpediteOrder command, CancellationToken cancellationToken)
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

        db.UseExpectedVersion(order, command.IfMatch);

        return order.Expedite(clock.GetUtcNow()) switch
        {
            OrderExpedited => await db.TrySaveChangesAsync("order", id, cancellationToken) is { } stale
                ? stale
                : VersionedOrder.From(order),
            ConflictError conflict => conflict,
        };
    }
}
