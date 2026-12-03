using Starter.SharedKernel;

namespace Starter.Orders.Domain.Events;

internal sealed record OrderShipped(OrderId OrderId, DateTimeOffset ShippedAt) : IDomainEvent
{
    public string AuditAction => "orders.order.shipped";
}
