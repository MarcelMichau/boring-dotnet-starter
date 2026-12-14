---
description: Use the Orders fixture to verify Location and ETag headers against SQL.
---
# Write an integration test

Check that the Location returned when you place an order points to a readable resource with the same ETag. Use the default Orders module and a running container runtime.

## 1. Use the module fixture

Create `tests/Modules/Orders/Acme.Shop.Orders.IntegrationTests/ReadBackTests.cs`. The existing fixture supplies SQL, the test API and a client with the requested permissions.

```csharp
using System.Net;
using Acme.Shop.Orders.Contracts;
using Acme.Shop.Testing;

namespace Acme.Shop.Orders.IntegrationTests;

[TestClass]
public sealed class ReadBackTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task PlaceOrder_LocationCanBeReadWithTheSameETag()
    {
        var ct = TestContext.CancellationToken;
        using var client = OrdersApi.Api.CreateUserClient(
            OrdersPermissions.Write, OrdersPermissions.Read);
        using var created = await client.PlaceAsync(ct: ct);
        await HttpAssert.StatusAsync(HttpStatusCode.Created, created);
        Assert.IsNotNull(created.Headers.Location);
        Assert.IsNotNull(created.Headers.ETag);

        using var read = await client.GetAsync(created.Headers.Location, ct);
        await HttpAssert.StatusAsync(HttpStatusCode.OK, read);
        Assert.AreEqual(created.Headers.ETag, read.Headers.ETag);
    }
}
```

## 2. Run the project

```sh
dotnet test --project tests/Modules/Orders/Acme.Shop.Orders.IntegrationTests
```

Expect 201 on creation, 200 on retrieval and matching ETags. The fixture runs the API in isolation. A live Worker can confirm an order between those two requests and change the ETag.

## 3. Check the permission boundary

Temporarily remove `OrdersPermissions.Read` from the client. Expect the second assertion to report 403. Restore the permission and rerun. For checks that require the Worker, use the [system tests](run-tests.md#2-exercise-real-dependencies).
