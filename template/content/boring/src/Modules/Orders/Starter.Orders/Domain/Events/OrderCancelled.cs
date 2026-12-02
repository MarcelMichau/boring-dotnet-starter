using Starter.SharedKernel;

namespace Starter.Orders.Domain.Events;

internal sealed record OrderCancelled(OrderId OrderId, string Reason, DateTimeOffset CancelledAt) : IDomainEvent
{
    public string AuditAction => "orders.order.cancelled";

    string? IDomainEvent.AuditReason => Reason;
}
