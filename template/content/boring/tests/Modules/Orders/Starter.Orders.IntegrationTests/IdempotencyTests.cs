using System.Net;
using System.Net.Http.Json;
using Starter.Modularity.Idempotency;
using Starter.Orders.Contracts;
using Starter.Testing;

namespace Starter.Orders.IntegrationTests;

[TestClass]
public sealed class IdempotencyTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task PlaceOrder_NoIdempotencyKey_Returns400()
    {
        using var client = OrdersApi.Api.CreateUserClient(OrdersPermissions.Write);

        using var response = await client.PostAsJsonAsync("/v1/orders", OrderRequests.NewOrder(), TestContext.CancellationToken);

        await HttpAssert.ProblemAsync(HttpStatusCode.BadRequest, "idempotency.key-required", response);
    }

    [TestMethod]
    public async Task PlaceOrder_SameKeyAndBody_ReplaysTheFirstResponse()
    {
        using var client = OrdersApi.Api.CreateUserClient(OrdersPermissions.Write);
        var key = Guid.NewGuid().ToString();

        using var first = await client.PlaceAsync(idempotencyKey: key, ct: TestContext.CancellationToken);
        using var second = await client.PlaceAsync(idempotencyKey: key, ct: TestContext.CancellationToken);

        await HttpAssert.StatusAsync(HttpStatusCode.Created, second);
        Assert.AreEqual(first.Headers.Location, second.Headers.Location);
        Assert.AreEqual(first.Headers.ETag, second.Headers.ETag);
        Assert.AreEqual(await first.Content.ReadAsStringAsync(TestContext.CancellationToken), await second.Content.ReadAsStringAsync(TestContext.CancellationToken));
        Assert.IsFalse(first.Headers.Contains(IdempotencyEndpoints.ReplayedHeaderName));
        Assert.AreEqual("true", second.Headers.GetValues(IdempotencyEndpoints.ReplayedHeaderName).Single());
    }

    [TestMethod]
    public async Task PlaceOrder_SameKeyDifferentBody_Returns422()
    {
        using var client = OrdersApi.Api.CreateUserClient(OrdersPermissions.Write);
        var key = Guid.NewGuid().ToString();

        using var first = await client.PlaceAsync(OrderRequests.NewOrder(lines: 1), key, TestContext.CancellationToken);
        using var second = await client.PlaceAsync(OrderRequests.NewOrder(lines: 2), key, TestContext.CancellationToken);

        await HttpAssert.StatusAsync(HttpStatusCode.Created, first);
        await HttpAssert.ProblemAsync(HttpStatusCode.UnprocessableEntity, "idempotency.key-reused", second);
    }

    [TestMethod]
    public async Task PlaceOrder_SameKeyDifferentCallers_CreatesTwoOrders()
    {
        using var alice = OrdersApi.Api.CreateUserClient(OrdersPermissions.Write);
        using var bob = OrdersApi.Api.CreateUserClient(OrdersPermissions.Write);
        var key = Guid.NewGuid().ToString();

        using var first = await alice.PlaceAsync(idempotencyKey: key, ct: TestContext.CancellationToken);
        using var second = await bob.PlaceAsync(idempotencyKey: key, ct: TestContext.CancellationToken);

        await HttpAssert.StatusAsync(HttpStatusCode.Created, second);
        Assert.AreNotEqual(first.Headers.Location, second.Headers.Location);
    }

    [TestMethod]
    public async Task PlaceOrder_RejectedRequestReplayed_ReplaysTheRejection()
    {
        using var client = OrdersApi.Api.CreateUserClient(OrdersPermissions.Write);
        var key = Guid.NewGuid().ToString();

        using var first = await client.PlaceAsync(OrderRequests.NewOrder(lines: 51), key, TestContext.CancellationToken);
        using var second = await client.PlaceAsync(OrderRequests.NewOrder(lines: 51), key, TestContext.CancellationToken);

        await HttpAssert.StatusAsync(HttpStatusCode.UnprocessableEntity, second);
        Assert.AreEqual("true", second.Headers.GetValues(IdempotencyEndpoints.ReplayedHeaderName).Single());
    }
}
