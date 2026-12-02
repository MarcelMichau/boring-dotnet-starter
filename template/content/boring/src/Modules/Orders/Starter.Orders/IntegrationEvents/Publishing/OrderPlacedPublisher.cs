using Starter.Messaging;
using Starter.Modularity.Persistence;
using Starter.Orders.Contracts.IntegrationEvents;
using Starter.Orders.Domain.Events;
using Starter.Orders.Persistence;

namespace Starter.Orders.IntegrationEvents.Publishing;

/// <summary>Domain event → <see cref="OrderPlacedV1"/> → outbox row, in the same SaveChanges as the order.</summary>
internal sealed class OrderPlacedPublisher(OrdersDbContext db, Outbox outbox) : IDomainEventHandler<OrderPlaced>
{
    public Task HandleAsync(OrderPlaced domainEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        outbox.Add(db, new OrderPlacedV1(domainEvent.OrderId.Value, domainEvent.CustomerReference, domainEvent.Total, domainEvent.PlacedAt));
        return Task.CompletedTask;
    }
}
