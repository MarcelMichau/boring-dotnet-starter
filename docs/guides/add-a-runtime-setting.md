---
description: Validate a checkout line limit and apply it without exceeding the module maximum.
---
# Add a runtime setting

Let operators temporarily lower the checkout line limit. Keep the existing code-owned `MaxLinesPerOrder` as an upper bound. Use the Orders sample under `src/Modules/Orders/Acme.Shop.Orders/`.

## 1. Validate the new value

Add this property to `OrdersRuntimeOptions` in `OrdersRuntimeOptions.cs`. The module already registers the class and its generated validator.

```csharp
[Range(1, 1000)]
public int CheckoutLineLimit { get; set; } = 1000;
```

The default leaves the existing limit in charge. For a separate options class, use the [runtime options registration pattern](../reference/runtime-settings.md).

## 2. Read it for each placement

In `Features/PlaceOrder/PlaceOrderHandler.cs`, add this line before the call to `Order.Place`.

```csharp
var limit = Math.Min(options.Value.MaxLinesPerOrder, runtimeOptions.CurrentValue.CheckoutLineLimit);
```

Replace the `options.Value.MaxLinesPerOrder` argument of `Order.Place` with `limit`. Keep the other arguments unchanged.

## 3. Check the boundary

In `src/Hosts/Acme.Shop.Api/appsettings.Development.json`, add `"CheckoutLineLimit": 1` inside `Runtime.Orders`. Restart the API. [Place one order](../getting-started/first-order.md) with a single line, then another with two distinct SKUs and a fresh key. Expect 201 followed by 422 with `orders.too-many-lines`.

Document `Runtime:Orders:CheckoutLineLimit`, its owner, range and effect in your generated `docs/runbooks.md`. In Azure use an unlabelled key in App Configuration. On an invalid refresh the last valid value remains active. See **Runtime setting rejected** in that runbook.
