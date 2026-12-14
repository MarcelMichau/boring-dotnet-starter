---
description: Publish OrderCancelledV1 in the same transaction as the order change and verify the outbox.
---
# Publish an integration event

Tell subscribers when an order is cancelled. Start with [Acme.Shop](../getting-started/quickstart.md) and work under `src/Modules/Orders/`. The domain already raises `OrderCancelled`. Keep the cancellation reason inside Orders.

## 1. Define the public payload

Create `Acme.Shop.Orders.Contracts/IntegrationEvents/OrderCancelledV1.cs`.

```csharp
using Acme.Shop.SharedKernel;

namespace Acme.Shop.Orders.Contracts.IntegrationEvents;

public sealed record OrderCancelledV1(Guid OrderId, DateTimeOffset CancelledAt)
    : IIntegrationEvent
{
    public static string Subject => "orders.order-cancelled.v1";
    public string OrderingKey => OrderId.ToString();
}
```

In the adjacent `OrderPlacedV1.cs`, add `[JsonSerializable(typeof(OrderCancelledV1))]` beside the existing `JsonSerializable` attribute on `OrdersIntegrationEventsJsonContext`. This gives the publisher a generated serializer.

## 2. Write to the outbox

Create `Acme.Shop.Orders/IntegrationEvents/Publishing/OrderCancelledPublisher.cs`.

```csharp
using Acme.Shop.Messaging;
using Acme.Shop.Modularity.Persistence;
using Acme.Shop.Orders.Contracts.IntegrationEvents;
using Acme.Shop.Orders.Domain.Events;
using Acme.Shop.Orders.Persistence;

namespace Acme.Shop.Orders.IntegrationEvents.Publishing;

internal sealed class OrderCancelledPublisher(OrdersDbContext db, Outbox outbox)
    : IDomainEventHandler<OrderCancelled>
{
    public Task HandleAsync(OrderCancelled domainEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        return outbox.AddAsync(db, new OrderCancelledV1(
            domainEvent.OrderId.Value, domainEvent.CancelledAt), cancellationToken);
    }
}
```

The domain event handler runs during the existing save. Use that same context. A second save or a direct broker send would bypass the [transaction boundary](../concepts/reliable-messaging.md).

## 3. Declare the event

In `Acme.Shop.Orders/OrdersModule.cs`, append this item to the `Publications` list in `Messaging` after the existing entry, separated by a comma.

```csharp
PublishedIntegrationEvent.For(OrdersIntegrationEventsJsonContext.Default.OrderCancelledV1)
```

In `AddCore`, register the publisher alongside `OrderPlacedPublisher`.

```csharp
builder.Services.AddDomainEventHandler<OrderCancelled, OrderCancelledPublisher>();
```

## 4. Include the job host

The expiry job also cancels orders. Its production host registers the outbox. Mirror that in `tests/Modules/Orders/Acme.Shop.Orders.IntegrationTests/JobDatabaseTests.cs`. In `RunJobAsync`, replace the line beginning `new OrdersModule().Jobs` with these lines.

```csharp
var orders = new OrdersModule();
builder.Services.AddOutboxMessaging(new IntegrationEventRegistry([orders.Messaging]));
orders.Jobs.Single(job => job.Name == name).Register(builder);
```

In `ExpireUnpaidOrders_OldPlacedOrder_IsCancelledAndAuditedAsTheJob`, add this assertion after checking the cancelled status.

```csharp
Assert.AreEqual(1, await OrdersApi.QueryAsync(db => db.OutboxMessages.CountAsync(
    m => m.OrderingKey == orderId.ToString() && m.Type == "orders.order-cancelled.v1", Ct)));
```

## 5. Check the result

Build the solution and review the [new event schema](run-tests.md#3-review-contract-changes). Run the Orders integration tests. Expect one matching outbox row for the expired order.

For a live check, [register a consumer](consume-an-event.md) before publishing. A subscription created afterwards won't receive earlier messages.
