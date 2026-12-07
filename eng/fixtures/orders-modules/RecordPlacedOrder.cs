using Acme.Shop.Billing.Domain;
using Acme.Shop.Billing.Persistence;
using Acme.Shop.Messaging;
using Acme.Shop.Orders.Contracts.IntegrationEvents;

namespace Acme.Shop.Billing.IntegrationEvents;

internal sealed class RecordPlacedOrder(BillingDbContext db, TimeProvider clock) : IIntegrationEventHandler<OrderPlacedV1>
{
    public Task<HandleResult> HandleAsync(OrderPlacedV1 integrationEvent, CancellationToken cancellationToken)
    {
        db.Items.Add(BillingItem.Create($"order-{integrationEvent.OrderId:N}-{Guid.NewGuid():N}", clock.GetUtcNow()));
        return Task.FromResult<HandleResult>(new Handled());
    }
}
