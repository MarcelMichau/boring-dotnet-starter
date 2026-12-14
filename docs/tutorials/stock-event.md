---
description: Publish StockRequestedV1 from Orders and update Inventory through a filtered Service Bus subscription.
---
# Connect Orders to Inventory

The [stock endpoint](stock-endpoint.md) reads the opening balances. Let the Worker update them when a customer places an order.

`OrderPlacedV1` contains the total but no line items. A total of 19 could mean one item at 19 or two at 9.50. Keep that published contract unchanged. Add a second event containing just enough information for Inventory.

## 1. Define the new event

Under `src/Modules/Orders/` create `Acme.Shop.Orders.Contracts/IntegrationEvents/StockRequestedV1.cs`.

```csharp
using Acme.Shop.SharedKernel;

namespace Acme.Shop.Orders.Contracts.IntegrationEvents;

public sealed record StockLine(string Sku, int Quantity);

public sealed record StockRequestedV1(Guid OrderId, IReadOnlyList<StockLine> Lines)
    : IIntegrationEvent
{
    public static string Subject => "orders.stock-requested.v1";
    public string OrderingKey => OrderId.ToString();
}
```

In the adjacent `OrderPlacedV1.cs`, add `[JsonSerializable(typeof(StockRequestedV1))]` beside the existing `JsonSerializable` attribute on `OrdersIntegrationEventsJsonContext`. This lets the outbox serialise both event types.

In `Acme.Shop.Orders/OrdersModule.cs`, replace the `Publications:` line in `Messaging`. Leave the Orders subscription unchanged.

```csharp
Publications:
[
    PublishedIntegrationEvent.For(OrdersIntegrationEventsJsonContext.Default.OrderPlacedV1),
    PublishedIntegrationEvent.For(OrdersIntegrationEventsJsonContext.Default.StockRequestedV1),
],
```

## 2. Queue both messages in the same save

Replace `HandleAsync` in `Acme.Shop.Orders/IntegrationEvents/Publishing/OrderPlacedPublisher.cs`.

```csharp
public async Task HandleAsync(OrderPlaced domainEvent, CancellationToken cancellationToken)
{
    ArgumentNullException.ThrowIfNull(domainEvent);
    var id = domainEvent.OrderId;
    var order = db.Orders.Local.Single(item => item.Id == id);
    var lines = order.Lines.Select(line => new StockLine(line.Sku, line.Quantity)).ToArray();

    await outbox.AddAsync(db, new OrderPlacedV1(id.Value, domainEvent.CustomerReference,
        domainEvent.Total, domainEvent.PlacedAt), cancellationToken);
    await outbox.AddAsync(db, new StockRequestedV1(id.Value, lines), cancellationToken);
}
```

The placement handler has already added the order to this context. `Local` reads the tracked aggregate before it reaches SQL. Both outbox rows commit with the order. They share an ordering key and have distinct message IDs.

## 3. Reference the contract

From the solution root, let Inventory reference the public Orders contracts. Keep its implementation and database private.

```sh
dotnet reference add src/Modules/Orders/Acme.Shop.Orders.Contracts --project src/Modules/Inventory/Acme.Shop.Inventory
```

## 4. Apply the quantities

Work in `src/Modules/Inventory/Acme.Shop.Inventory/`. Create `IntegrationEvents/Consuming/StockRequestedConsumer.cs`.

```csharp
using Acme.Shop.Inventory.Persistence;
using Acme.Shop.Messaging;
using Acme.Shop.Orders.Contracts.IntegrationEvents;

namespace Acme.Shop.Inventory.IntegrationEvents.Consuming;

internal sealed class StockRequestedConsumer(InventoryDbContext db)
    : IIntegrationEventHandler<StockRequestedV1>
{
    public async Task<HandleResult> HandleAsync(StockRequestedV1 integrationEvent,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        foreach (var line in integrationEvent.Lines)
        {
            var item = await db.StockItems.FindAsync([line.Sku], cancellationToken);
            item?.Allocate(line.Quantity);
        }

        return new Handled();
    }
}
```

`FindAsync` looks up a tracked SKU by its primary key. The null check skips products outside our two-item catalogue. The dispatcher saves tracked changes and the inbox entry together after `Handled`. Calling `SaveChangesAsync` inside the consumer would split that work.

## 5. Subscribe to the Orders topic

Add these imports to `InventoryModule.cs`.

```csharp
using Acme.Shop.Inventory.IntegrationEvents.Consuming;
using Acme.Shop.Orders.Contracts;
using Acme.Shop.Orders.Contracts.IntegrationEvents;
```

Replace the `Messaging` property.

```csharp
public MessagingDescription Messaging { get; } = new(
    Topic: InventoryTopic.Name,
    Publications: [],
    Subscriptions:
    [
        new SubscriptionDescription(Topic: OrdersTopic.Name, Name: InventoryDbContext.Schema,
            Consumers: [IntegrationEventConsumer.For<StockRequestedV1,
                StockRequestedConsumer, InventoryDbContext>()]),
    ]);
```

The resulting subscription is `orders/inventory`. The topic comes from the publisher, the subscription name comes from the receiving module and the registry derives the subject filter from the handler. The existing `orders/orders` subscription still handles `OrderPlacedV1`.

```sh
dotnet test --project tests/Acme.Shop.ArchitectureTests
```

Expect the module and messaging rules to pass. If composition fails, compare the published type, topic and consumer registration. Next, [update the tests that assumed one message per order and prove redelivery is safe](stock-replay.md).
