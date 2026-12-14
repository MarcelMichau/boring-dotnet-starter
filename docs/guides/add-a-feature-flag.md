---
description: Gate the order status route and check its behaviour with the flag off and on.
---
# Add a feature flag

Make the [order status endpoint](add-an-endpoint.md) optional. Use the default Orders module under `src/Modules/Orders/Acme.Shop.Orders/`.

## 1. Assign an owner

Add a constant to `OrdersFeatures.cs` inside `OrdersFeatures`. Choose a future removal date for your rollout. Architecture tests reject expired flags.

```csharp
[FeatureFlag(Owner = "orders-team", RemoveBy = "2027-03-31")]
public const string StatusLookup = "Orders.StatusLookup";
```

## 2. Gate the route

In `Features/GetOrder/GetOrderStatusEndpoint.cs`, import `Acme.Shop.Modularity.Features`. Insert this call after `.RequirePermission(OrdersPermissions.Read)` in the endpoint chain.

```csharp
.RequireFeature(OrdersFeatures.StatusLookup)
```

Keep the permission check. The permission determines who can call the route. The flag determines when it is available.

## 3. Try both states

Start the API with the flag absent. With a valid read token and an existing order, expect the status route to return 404. Now append this object to `feature_management.feature_flags` in `src/Hosts/Acme.Shop.Api/appsettings.Development.json`.

```json
{ "id": "Orders.StatusLookup", "enabled": true, "telemetry": { "enabled": true } }
```

Restart the API. The same request should return 200. If it still returns 404, check that the original order route works and that the flag ID matches the constant exactly.

In Azure use the environment's App Configuration store. Deployments leave flag values alone. See [targeting, refresh and retirement](../reference/feature-flags.md).
