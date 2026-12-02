using Starter.SharedKernel;

namespace Starter.Orders.Domain.Events;

internal sealed record OrderPlaced(OrderId OrderId, DateTimeOffset PlacedAt) : IDomainEvent
{
    public string AuditAction => "orders.order.placed";
}
