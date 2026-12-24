---
description: Map a protected stock query and verify its opening balance through the generated Inventory fixture.
---
# Read stock through the API

Continue with the [Inventory schema](inventory.md). You’ll expose `GET /v1/inventory/stock` to callers with `Inventory.Read` and check the result against real SQL.

## 1. Map the query

In `src/Modules/Inventory/Acme.Shop.Inventory/` create `Features/GetStock/GetStockEndpoint.cs`.

```csharp
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Acme.Shop.Inventory.Contracts;
using Acme.Shop.Inventory.Persistence;
using Acme.Shop.Modularity;

namespace Acme.Shop.Inventory.Features.GetStock;

internal static class GetStockEndpoint
{
    internal sealed record Balance(string Sku, int Available);

    public static void Map(IEndpointRouteBuilder module) =>
        module.MapGet("/stock", async (InventoryDbContext db, CancellationToken ct) =>
            TypedResults.Ok(await db.StockItems
                .OrderBy(item => item.Sku)
                .Select(item => new Balance(item.Sku, item.Available))
                .ToListAsync(ct)))
            .WithName("GetStock")
            .WithSummary("List stock balances")
            .RequirePermission(InventoryPermissions.Read);
}
```

The response contains the two fields a caller needs. Keep `Balance` internal so the generated request delegate can access it. The database sorts the results by SKU.

## 2. Register the endpoint

In `InventoryModule.cs` add `using Acme.Shop.Inventory.Features.GetStock;`. Inside `MapApi`, insert this line after `GetInventoryAuditEndpoint.Map(module);`.

```csharp
GetStockEndpoint.Map(module);
```

The group supplies `/inventory` and the host supplies the API version. `InventoryPermissions.Read` already exists in the generated contracts project.

## 3. Test the opening balance

Create `tests/Modules/Inventory/Acme.Shop.Inventory.IntegrationTests/StockTests.cs`.

```csharp
using System.Net;
using Acme.Shop.Inventory.Contracts;
using Acme.Shop.Testing;

namespace Acme.Shop.Inventory.IntegrationTests;

[TestClass]
public sealed class StockTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task GetStock_ReaderSeesOpeningBalance()
    {
        var ct = TestContext.CancellationToken;
        using var client = InventoryApi.Api.CreateUserClient(InventoryPermissions.Read);
        using var response = await client.GetAsync(new Uri("/v1/inventory/stock", UriKind.Relative), ct);
        await HttpAssert.StatusAsync(HttpStatusCode.OK, response);
        var items = await response.Content.ReadFromJsonAsync<Balance[]>(ct);
        Assert.IsNotNull(items);
        Assert.AreEqual(100, items.Single(item => item.Sku == "SKU-1").Available);
    }

    private sealed record Balance(string Sku, int Available);
}
```

Start your container runtime and run the project.

```sh
dotnet test --project tests/Modules/Inventory/Acme.Shop.Inventory.IntegrationTests
```

Expect 200 and 100 units of `SKU-1`. The generated authorisation matrix also exercises access to the new route. If SQL reports a missing table, check that the migration belongs to `InventoryDbContext`. The fixture starts a fresh database independently of the development AppHost.

The build updates `openapi/v1.json`. You’ll review it alongside the [new event contract](stock-event.md).
