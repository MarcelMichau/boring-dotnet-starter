using Starter.Modularity;
using Starter.Orders.Domain;
using Starter.Orders.Persistence;
using Starter.SharedKernel;

namespace Starter.Orders.Features.CancelOrder;

internal union CancelOrderResult(VersionedOrder, NotFoundError, ConflictError, PreconditionFailedError);

internal sealed class CancelOrderHandler(OrdersDbContext db, TimeProvider clock)
{
    public async Task<CancelOrderResult> HandleAsync(CancelOrder command, CancellationToken cancellationToken) =>
        await db.LoadForChangeAsync(new OrderId(command.OrderId), command.IfMatch, cancellationToken) switch
        {
            Order order => await CancelAsync(order, command.Reason, cancellationToken),
            NotFoundError missing => missing,
            PreconditionFailedError stale => stale,
        };

    private async Task<CancelOrderResult> CancelAsync(Order order, string reason, CancellationToken cancellationToken)
    {
        if (order.Cancel(reason, clock.GetUtcNow()) is ConflictError conflict)
        {
            return conflict;
        }

        if (await db.TrySaveChangesAsync("order", order.Id.ToString(), cancellationToken) is { } stale)
        {
            return stale;
        }

        return VersionedOrder.From(order);
    }
}
