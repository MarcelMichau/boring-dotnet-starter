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
    public async Task<ExpediteOrderResult> HandleAsync(ExpediteOrder command, CancellationToken cancellationToken) =>
        await db.LoadForChangeAsync(new OrderId(command.OrderId), command.IfMatch, cancellationToken) switch
        {
            Order order => await ExpediteAsync(order, cancellationToken),
            NotFoundError missing => missing,
            PreconditionFailedError stale => stale,
        };

    private async Task<ExpediteOrderResult> ExpediteAsync(Order order, CancellationToken cancellationToken) =>
        order.Expedite(clock.GetUtcNow()) switch
        {
            OrderExpedited => await db.TrySaveChangesAsync("order", order.Id.ToString(), cancellationToken) is { } stale
                ? stale
                : VersionedOrder.From(order),
            ConflictError conflict => conflict,
        };
}
