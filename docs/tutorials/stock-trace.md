---
description: Place an order in Scalar, observe the stock balance and follow the API and Worker spans in Aspire.
---
# Follow an order into Inventory

With the [replay tests](stock-replay.md) complete, run the system locally. You’ll use the API twice to see what changed and the trace to understand how it happened.

## 1. Start the application

From `Acme.Shop/`, create a local user token before starting Aspire. Copy the token printed on its own line and keep it private.

```sh
dotnet scripts/dev-token.cs -- --scope Inventory.Read --scope Orders.Write --scope Orders.Read
dotnet aspire run
```

Open the dashboard. Wait for `migrations` to exit with code 0 and for `api`, `worker` and `orders-inventory-sub` to be healthy. Open the API's HTTP endpoint and append `/scalar/`.

## 2. Read the initial stock

In Scalar choose **Inventory → List stock balances → Test Request**. Send `GET /v1/inventory/stock` without credentials. Expect 401. Under **Authentication**, paste the token into **Bearer Token** and try again. Expect 200.

```json
[
  { "sku": "SKU-1", "available": 100 },
  { "sku": "SKU-2", "available": 100 }
]
```

A 403 means the caller lacks `Inventory.Read`. If the numbers differ, record the starting balances. Aspire keeps local SQL data across restarts and the migration seeds the rows only once.

## 3. Order two units

Choose **Orders → Place an order → Test Request**. For `POST /v1/orders`, set `Idempotency-Key` to `0a17006d-6f0a-4dc3-b52a-89912287aa21` and send this body.

```json
{
  "customerReference": "stock-demo",
  "deliveryAddress": "1 Test Street",
  "lines": [
    { "sku": "SKU-1", "quantity": 2, "unitPrice": 9.50 }
  ]
}
```

Expect 201 and a total of 19. Read stock again. The API commits the order before the Worker processes the request, so the first read can still show 100. Refresh the stock query until `SKU-1` shows 98 and `SKU-2` still shows 100.

Repeating the POST with the same key and body exercises HTTP idempotency. Use a new key to place a new order. The [replay test](stock-replay.md) exercises the separate inbox check after publication.

## 4. Follow the trace

Open **Traces** in Aspire and select the API's `POST` for Orders. The route may show `{version:apiVersion}`. Find these spans under the same trace ID.

| Resource | Span | What happened |
| --- | --- | --- |
| `api` | `POST /v{version:apiVersion}/orders/` | Saved the order and two outbox messages |
| `worker` | `process orders.order-placed.v1` | Handled confirmation in Orders |
| `worker` | `process orders.stock-requested.v1` | Applied the quantities in Inventory |

The two consumers run independently. The relay batches messages and [links its own span](../reference/telemetry.md#end-to-end-correlation-across-the-outbox) to the original trace. Each stock query has a separate trace.

If stock stays unchanged, check that `orders-inventory-sub` existed before placement and inspect Worker logs for the stock subject. If the trace is incomplete, allow time for telemetry export and reopen it. See [Investigate a request](../guides/investigate-a-request.md) for the next checks.

Stop Aspire with **Ctrl+C**. You now have a module with its own SQL schema, a protected read endpoint and an independent consumer. To extend the exercise, decide how Inventory should release allocations when [an order is cancelled](../guides/publish-an-event.md).
