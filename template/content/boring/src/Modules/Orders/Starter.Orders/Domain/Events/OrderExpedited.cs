using Starter.SharedKernel;

namespace Starter.Orders.Domain.Events;

internal sealed record OrderExpedited(OrderId OrderId, DateTimeOffset ExpeditedAt) : IDomainEvent
{
    public string AuditAction => "orders.order.expedited";
}
