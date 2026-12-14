---
description: Expose order status through a versioned GET route and check its OpenAPI contract.
---
# Add an API endpoint

Return just the status of an order at `GET /v1/orders/{id}/status`. Start with the [default solution](../getting-started/quickstart.md). The existing query already handles missing orders, so this endpoint can reuse it.

## 1. Map the result

Create `src/Modules/Orders/Acme.Shop.Orders/Features/GetOrder/GetOrderStatusEndpoint.cs`.

```csharp
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Acme.Shop.Modularity;
using Acme.Shop.Orders.Contracts;
using Acme.Shop.SharedKernel;

namespace Acme.Shop.Orders.Features.GetOrder;

internal static class GetOrderStatusEndpoint
{
    public static void Map(IEndpointRouteBuilder orders) =>
        orders.MapGet("/{id:guid}/status", async Task<IResult> (
            Guid id, GetOrderHandler handler, CancellationToken ct) =>
            await handler.HandleAsync(id, ct) switch
            {
                VersionedOrder found => TypedResults.Ok(found.Order.Status),
                NotFoundError missing => missing.ToProblem(),
            })
            .WithName("GetOrderStatus")
            .WithSummary("Get the current order status")
            .RequirePermission(OrdersPermissions.Read)
            .Produces<string>()
            .ProducesProblem(StatusCodes.Status404NotFound);
}
```

The success response is a JSON string. The missing-order branch preserves the [standard problem response](../reference/api.md#errors-problemdetails-everywhere).

## 2. Register the route

In the same module's `OrdersModule.cs`, add this line immediately after `GetOrderEndpoint.Map(orders);` in `MapApi`.

```csharp
GetOrderStatusEndpoint.Map(orders);
```

The host supplies the version prefix. Adding `/v1` here would duplicate it.

## 3. Verify the contract

Run `dotnet build Acme.Shop.slnx` from the solution root. Restart Aspire and [place an order](../getting-started/first-order.md). In Scalar call the new operation with that ID and a token carrying `Orders.Read`. Expect 200 with the current status. A fresh, unused GUID should return 404.

Review the new path and response types using the [contract tests](run-tests.md#3-review-contract-changes). If the route is missing, check the call to `Map` and restart the API.
