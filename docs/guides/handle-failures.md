---
description: Reject a retired SKU with a domain error and verify the API returns 422.
---
# Handle an expected failure

Reject a business rule violation and return an error a caller can act on. This exercise extends the sample Orders module without adding a new HTTP response type.

## 1. Add the rule

In `src/Modules/Orders/Acme.Shop.Orders/Domain/Order.cs`, add the following check inside `Place` before it constructs the order. This example reserves the SKU `RETIRED`.

```csharp
if (lines.Any(line => string.Equals(line.Sku, "RETIRED", StringComparison.OrdinalIgnoreCase)))
{
    return new RuleBrokenError("orders.retired-sku", "Choose an active SKU.");
}
```

Use a stable machine-readable code. Leave customer data out of the error detail.

## 2. Check the return path

Follow `PlaceOutcome` into `Features/PlaceOrder/PlaceOrderHandler.cs`. Its `PlaceOrderResult` already includes `RuleBrokenError`. The endpoint maps that case with `e.ToProblem()` and declares a 422 response.

If you introduce another failure type, add it to each affected union and map it explicitly at the boundary. Avoid a catch-all switch arm so the compiler can flag missing cases.

## 3. Exercise both paths

Restart the API and [place an order](../getting-started/first-order.md) with `sku` set to `RETIRED`. Expect 422 with code `orders.retired-sku`. Retry with an active SKU and a **new** idempotency key. Expect 201.

A 400 indicates an invalid request shape. Check the JSON and required headers before debugging the domain rule. See [expected failures](../concepts/failures.md).
