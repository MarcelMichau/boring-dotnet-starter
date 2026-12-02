using Starter.SharedKernel;

namespace Starter.Orders.Domain.Events;

internal sealed record OrderPlaced(OrderId OrderId, string CustomerReference, decimal Total, DateTimeOffset PlacedAt) : IDomainEvent
{
    public string AuditAction => "orders.order.placed";
}
