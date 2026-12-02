using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Starter.Messaging;
using Starter.Orders.Contracts.IntegrationEvents;
using Starter.Orders.Domain;
using Starter.Orders.Persistence;
using Starter.SharedKernel;

namespace Starter.Orders.IntegrationEvents.Consuming;

/// <summary>
/// The module's own async work on its <c>orders/orders</c> subscription: a placed order is confirmed after the request
/// that placed it has returned. Idempotent through the inbox; the confirmation is audited on behalf of the caller who
/// placed the order (<c>initiated-by</c>).
/// </summary>
internal sealed partial class OrderPlacedConsumer(OrdersDbContext db, TimeProvider clock, ILogger<OrderPlacedConsumer> logger)
    : IIntegrationEventHandler<OrderPlacedV1>
{
    public async Task<HandleResult> HandleAsync(OrderPlacedV1 integrationEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);

        var order = await db.Orders.SingleOrDefaultAsync(o => o.Id == new OrderId(integrationEvent.OrderId), cancellationToken);
        if (order is null)
        {
            return new Poison($"Order '{integrationEvent.OrderId}' does not exist.");
        }

        return order.Confirm(clock.GetUtcNow()) switch
        {
            Domain.Events.OrderConfirmed => new Handled(),
            ConflictError conflict => NothingToDo(integrationEvent.OrderId, conflict),
        };
    }

    /// <summary>Cancelled before confirmation, or already confirmed: nothing left to do.</summary>
    private Handled NothingToDo(Guid orderId, ConflictError conflict)
    {
        LogNotConfirmed(logger, orderId, conflict.Code);
        return new Handled();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Order {OrderId} was not confirmed: {Reason}")]
    private static partial void LogNotConfirmed(ILogger logger, Guid orderId, string reason);
}
