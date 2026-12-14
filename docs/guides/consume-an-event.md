---
description: Handle OrderCancelledV1 on an existing subscription and verify delivery in the Worker.
---
# Consume an integration event

Use the existing `orders/orders` subscription to observe cancellations. For a repeatable manual check, [generate the solution](../getting-started/quickstart.md#create-a-solution) with `--workflows false` so shipping cannot race the cancellation. [Add the cancellation event](publish-an-event.md) before registering the consumer.

## 1. Implement the handler

Create `src/Modules/Orders/Acme.Shop.Orders/IntegrationEvents/Consuming/CancellationConsumer.cs`.

```csharp
using Microsoft.Extensions.Logging;
using Acme.Shop.Messaging;
using Acme.Shop.Orders.Contracts.IntegrationEvents;

namespace Acme.Shop.Orders.IntegrationEvents.Consuming;

internal sealed partial class CancellationConsumer(ILogger<CancellationConsumer> logger)
    : IIntegrationEventHandler<OrderCancelledV1>
{
    public Task<HandleResult> HandleAsync(
        OrderCancelledV1 integrationEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        cancellationToken.ThrowIfCancellationRequested();
        LogCancellation(logger, integrationEvent.CancelledAt);
        return Task.FromResult<HandleResult>(new Handled());
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Cancellation received for {CancelledAt}")]
    private static partial void LogCancellation(ILogger logger, DateTimeOffset cancelledAt);
}
```

For a business change, inject the receiving module's database context and change tracked entities. The processor saves those changes with the inbox entry. Logs and external side effects can repeat if the transaction fails.

## 2. Add the handler to the subscription

In `OrdersModule.cs`, append this expression to the existing subscription's `Consumers` list after the `OrderPlacedV1` entry, separated by a comma. Keep both entries.

```csharp
IntegrationEventConsumer.For<OrderCancelledV1, CancellationConsumer, OrdersDbContext>()
```

The last type argument identifies the context that owns the inbox. A different module needs its own subscription and a reference to the publisher's contracts.

## 3. Observe delivery

Run the [architecture tests](verify-boundaries.md). Restart the AppHost so it applies the subscription filter.

[Place an order](../getting-started/first-order.md), read it after confirmation and copy its current ETag. In Scalar send `POST /v1/orders/{id}/cancel` with that `If-Match` value and body `{"reason":"test cancellation"}`. Expect the Worker log to contain `Cancellation received`. A 412 means the order changed. Read it again before retrying.

If the API succeeded but nothing arrived, check the event subject, subscription and [dead-letter queue](replay-dead-letters.md).
