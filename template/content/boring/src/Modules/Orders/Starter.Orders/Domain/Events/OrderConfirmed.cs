using Starter.SharedKernel;

namespace Starter.Orders.Domain.Events;

internal sealed record OrderConfirmed(OrderId OrderId, DateTimeOffset ConfirmedAt) : IDomainEvent
{
    public string AuditAction => "orders.order.confirmed";
}
