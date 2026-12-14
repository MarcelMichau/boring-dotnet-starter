---
description: Find the endpoint, handler, domain rules and persistence code behind an Orders request.
---
# Explore the solution

Open `Acme.Shop.slnx` in the directory you generated. Start with the [order you just created](first-order.md) and follow the write path.

## Follow a request

Open `src/Modules/Orders/Acme.Shop.Orders/`. Each path in the table starts there.

| File | What to look for |
| --- | --- |
| `OrdersModule.cs` | The route group for Orders and the features registered on it. |
| `Features/PlaceOrder/PlaceOrderEndpoint.cs` | The write permission, idempotency requirement and mapping to HTTP 201. |
| `Features/PlaceOrder/PlaceOrderHandler.cs` | How the request becomes order lines and how a valid order is saved. |
| `Domain/Order.cs` | Business rules, including the check for duplicate SKUs. |
| `Features/GetOrder/GetOrderEndpoint.cs` | The read permission and the response when the ID doesn't exist. |

To see a business rule in action, send the same order with a fresh idempotency key and two lines with the same SKU. Expect **422**. Combine their quantities into a single line to satisfy the rule.

## Find the hosts

Under `src/Hosts/`, the AppHost starts the local dependencies and coordinates startup. The API handles HTTP requests. The Worker handles background processing, including [delivery of integration events](../concepts/reliable-messaging.md).

Modules contain the business logic. The hosts discover them through `src/Modules/Acme.Shop.Modules/ModuleCatalog.cs`.

## Try your own change

[Build an Inventory module](../tutorials/inventory.md) to see how a second module reacts to an order. For just the scaffolding steps, see [Add a module](../guides/add-a-module.md). If you're starting a real project, you can [generate a solution without Orders](../reference/template-options.md#solution-options) and add your own first module.
