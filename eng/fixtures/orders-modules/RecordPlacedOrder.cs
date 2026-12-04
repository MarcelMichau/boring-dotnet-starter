using Acme.Shop.Billing.Domain;
using Acme.Shop.Billing.Persistence;
using Acme.Shop.Messaging;
using Acme.Shop.Orders.Contracts.IntegrationEvents;

namespace Acme.Shop.Billing.IntegrationEvents;

internal sealed class RecordPlacedOrder(BillingDbContext db, TimeProvider clock) : IIntegrationEventHandler<OrderPlacedV1>
{
    public Task<HandleResult> HandleAsync(OrderPlacedV1 integrationEvent, CancellationToken cancellationToken)
    {
        // Each invocation would write a distinct item, so the test detects duplicate execution even with a unique index.
        db.Items.Add(BillingItem.Create($"order-{integrationEvent.OrderId:N}-{Guid.NewGuid():N}", clock.GetUtcNow()));
        return Task.FromResult<HandleResult>(new Handled());
    }
}
