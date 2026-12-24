---
description: Select the right outbox row, update contract snapshots and replay a stock request through the Service Bus emulator.
---
# Prove stock changes only once

After [publishing two events](stock-event.md), the order ID alone no longer identifies one outbox row. Fix the existing lookups, then use the generated replay test to exercise the real Worker.

## 1. Keep the Orders tests specific

In `tests/Modules/Orders/Acme.Shop.Orders.IntegrationTests/` edit `PlaceOrderTests.cs` and `OrderPlacedConsumerTests.cs`. Each has one `db.OutboxMessages.SingleAsync` lookup by ordering key. Add `m.Type == OrderPlacedV1.Subject &&` before the existing comparison. Keep the original ID and cancellation token in each file.

For example, the lookup in `PlaceOrderTests.cs` becomes the following.

```csharp
var outbox = await OrdersApi.QueryAsync(db => db.OutboxMessages.SingleAsync(
    m => m.Type == OrderPlacedV1.Subject && m.OrderingKey == order.Id.ToString(),
    TestContext.CancellationToken));
```

## 2. Let the replay helper select a subject

All remaining code edits are in `tests/Acme.Shop.SystemTests/OrderMessagingTests.cs`. Replace `OutboxMessageIdAsync`. Existing callers default to the original event.

```csharp
private async Task<string> OutboxMessageIdAsync(Guid orderId, string? subject = null) =>
    (await ScalarAsync<Guid>(
        "SELECT Id FROM orders.OutboxMessages WHERE OrderingKey = @key AND Type = @type",
        ("key", orderId.ToString()), ("type", subject ?? OrderPlacedV1.Subject))).ToString();
```

Make these edits so the same helper can place an order for a different SKU and replay the matching message.

| Location | Change |
| --- | --- |
| `PlaceOrderAsync` declaration | Use `PlaceOrderAsync(string sku = "SKU-1")`. |
| `PlaceOrderAsync` request body | Replace `new { sku = "SKU-1", quantity = 1, unitPrice = 9.5m }` with `new { sku, quantity = 1, unitPrice = 9.5m }`. |
| `Replay` declaration | Append `string? subject` after `string subscription` in the parameter list. |
| `Replay` object initialiser | Set `Subject = subject ?? OrderPlacedV1.Subject,`. |
| `AssertReplayHandledOnceAsync` declaration | Use `AssertReplayHandledOnceAsync(string subscription, string? subject = null, string sku = "SKU-1")`. |
| Inside that method only | Call `PlaceOrderAsync(sku)`, `OutboxMessageIdAsync(orderId, subject)` and `Replay(payload, orderId, messageId, subscription, subject)`. |

Keep the original copy's `OriginalMessageId` and `DeliverTo` properties. The broker sees a new transport ID, while the inbox recognises the original message.

## 3. Check the business result

Add this test inside `OrderMessagingTests`. Use `SKU-2` to isolate the assertion from the original replay test.

```csharp
[TestMethod]
public async Task StockRequestedV1_Replayed_AllocatesOnce()
{
    const string sql = "SELECT Available FROM inventory.StockItems WHERE Sku = 'SKU-2'";
    var before = await ScalarAsync<int>(sql);
    await AssertReplayHandledOnceAsync("inventory", StockRequestedV1.Subject, "SKU-2");
    Assert.AreEqual(before - 1, await ScalarAsync<int>(sql));
}
```

The helper waits for the first inbox entry, stops the Worker, sends a targeted copy and confirms it reaches the subscription. It restarts the Worker and checks the copy is settled without a second inbox entry or a dead letter. The balance assertion catches both a missing allocation and a double allocation.

## 4. Review the contracts and run the tests

From the solution root, run the contract suite. Expect a difference for the new event. The build has already added the new routes to the OpenAPI document. Regenerate the event schemas in Bash.

```sh
dotnet test --project tests/Acme.Shop.ContractTests
UPDATE_SNAPSHOTS=1 dotnet test --project tests/Acme.Shop.ContractTests
```

Inspect `openapi/v1.json` for `/v1/inventory/audit` and `/v1/inventory/stock`. Check `contracts/orders.stock-requested.v1.schema.json` for `orderId` and `lines` with `sku` and `quantity`. The original `orders.order-placed.v1.schema.json` should be unchanged.

With containers running and the development AppHost stopped, run the following.

```sh
dotnet test --project tests/Acme.Shop.ContractTests
dotnet test --project tests/Modules/Orders/Acme.Shop.Orders.IntegrationTests
dotnet test --project tests/Modules/Inventory/Acme.Shop.Inventory.IntegrationTests
dotnet test --project tests/Acme.Shop.SystemTests
```

Expect `StockRequestedV1_Replayed_AllocatesOnce` and the original Orders tests to pass. If the copy never arrives, check the subject and `inventory` subscription name. If the balance drops twice, check that `OriginalMessageId` survived replay.

Next, [place an order and follow its trace](stock-trace.md).
