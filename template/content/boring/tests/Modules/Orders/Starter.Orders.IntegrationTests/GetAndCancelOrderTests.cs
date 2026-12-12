using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Starter.Orders.Contracts;
using Starter.Orders.Domain;
using Starter.Orders.Persistence;
using Starter.Testing;

namespace Starter.Orders.IntegrationTests;

[TestClass]
public sealed class GetAndCancelOrderTests
{
    public TestContext TestContext { get; set; } = null!;

    private CancellationToken Ct => TestContext.CancellationToken;

    [TestMethod]
    public async Task GetOrder_Existing_Returns200WithTheCurrentETag()
    {
        using var client = OrdersApi.Api.CreateUserClient(OrdersPermissions.Write, OrdersPermissions.Read);
        var (order, etag) = await PlaceAsync(client);

        using var response = await client.GetAsync(new Uri($"/v1/orders/{order.Id}", UriKind.Relative), Ct);

        await HttpAssert.StatusAsync(HttpStatusCode.OK, response);
        Assert.AreEqual(etag, response.Headers.ETag?.ToString());
        Assert.AreEqual(order.Id, (await response.Content.ReadFromJsonAsync<OrderDto>(Ct))!.Id);
    }

    [TestMethod]
    public async Task GetOrder_Unknown_Returns404()
    {
        using var client = OrdersApi.Api.CreateUserClient(OrdersPermissions.Read);

        using var response = await client.GetAsync(new Uri($"/v1/orders/{Guid.NewGuid()}", UriKind.Relative), Ct);

        await HttpAssert.ProblemAsync(HttpStatusCode.NotFound, "order.not-found", response);
    }

    [TestMethod]
    public async Task CancelOrder_CurrentETag_Returns200WithNewETagAndAuditsTheReason()
    {
        var caller = ApiFactory.NewObjectId();
        using var client = OrdersApi.Api.CreateUserClientAs(caller, OrdersPermissions.Write);
        var (order, etag) = await PlaceAsync(client);

        using var response = await client.CancelAsync(order.Id, etag, "customer changed their mind", Ct);

        await HttpAssert.StatusAsync(HttpStatusCode.OK, response);
        var cancelled = (await response.Content.ReadFromJsonAsync<OrderDto>(Ct))!;
        Assert.AreEqual("Cancelled", cancelled.Status);
        Assert.AreEqual("customer changed their mind", cancelled.CancellationReason);
        Assert.AreNotEqual(etag, response.Headers.ETag?.ToString());

        var audit = await OrdersApi.QueryAsync(db => db.AuditEntries.SingleAsync(a => a.EntityId == order.Id.ToString() && a.Action == "orders.order.cancelled", Ct));
        Assert.AreEqual("customer changed their mind", audit.Reason);
        Assert.AreEqual(caller, audit.ActorId);
        var status = JsonElement.Parse(audit.Changes).EnumerateArray().Single(c => c.GetProperty("property").GetString() == "Status");
        Assert.AreEqual("Placed", status.GetProperty("from").GetString());
        Assert.AreEqual("Cancelled", status.GetProperty("to").GetString());
    }

    [TestMethod]
    public async Task CancelOrder_NoIfMatch_Returns428()
    {
        using var client = OrdersApi.Api.CreateUserClient(OrdersPermissions.Write);
        var (order, _) = await PlaceAsync(client);

        using var response = await client.CancelAsync(order.Id, ifMatch: null, ct: Ct);

        await HttpAssert.ProblemAsync(HttpStatusCode.PreconditionRequired, "concurrency.if-match-required", response);
    }

    [TestMethod]
    [DataRow("stale")]
    [DataRow("garbage")]
    public async Task CancelOrder_ETagThatDoesNotMatch_Returns412AndChangesNothing(string kind)
    {
        using var client = OrdersApi.Api.CreateUserClient(OrdersPermissions.Write);
        var (order, etag) = await PlaceAsync(client);
        var ifMatch = kind == "garbage" ? "\"not-a-version\"" : etag;
        if (kind == "stale")
        {
            using var changed = await client.CancelAsync(order.Id, etag, ct: Ct);
            await HttpAssert.StatusAsync(HttpStatusCode.OK, changed);
        }

        var auditBefore = await AuditCountAsync(order.Id);
        using var response = await client.CancelAsync(order.Id, ifMatch, ct: Ct);

        await HttpAssert.ProblemAsync(HttpStatusCode.PreconditionFailed, "order.precondition-failed", response);
        Assert.AreEqual(auditBefore, await AuditCountAsync(order.Id));
    }

    [TestMethod]
    public async Task CancelOrder_AnotherRequestWinsBeforeSave_Returns412AndAuditsOnlyTheWinner()
    {
        using var winner = OrdersApi.Api.CreateUserClient(OrdersPermissions.Write);
        var (order, etag) = await PlaceAsync(winner);
        var race = new CancelBeforeSave(winner, order.Id, etag);
        await using var api = OrdersApi.Api.WithWebHostBuilder(host => host.ConfigureTestServices(services =>
            services.ConfigureDbContext<OrdersDbContext>(options => options.AddInterceptors(race))));
        using var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", TestTokens.ForUser(ApiFactory.NewObjectId(), OrdersPermissions.Write));

        using var response = await client.CancelAsync(order.Id, etag, "loser", Ct);

        await HttpAssert.ProblemAsync(HttpStatusCode.PreconditionFailed, "order.precondition-failed", response);
        var saved = await OrdersApi.QueryAsync(db => db.Orders.SingleAsync(o => o.Id == new OrderId(order.Id), Ct));
        Assert.AreEqual("winner", saved.CancellationReason);
        var audit = await OrdersApi.QueryAsync(db => db.AuditEntries.SingleAsync(
            a => a.EntityId == order.Id.ToString() && a.Action == "orders.order.cancelled", Ct));
        Assert.AreEqual("winner", audit.Reason);
    }

    [TestMethod]
    public async Task CancelOrder_AlreadyCancelled_Returns409AndWritesNoAuditEntry()
    {
        using var client = OrdersApi.Api.CreateUserClient(OrdersPermissions.Write);
        var (order, etag) = await PlaceAsync(client);
        using var first = await client.CancelAsync(order.Id, etag, ct: Ct);
        var current = first.Headers.ETag!.ToString();
        var auditBefore = await AuditCountAsync(order.Id);

        using var response = await client.CancelAsync(order.Id, current, ct: Ct);

        await HttpAssert.ProblemAsync(HttpStatusCode.Conflict, "orders.already-cancelled", response);
        Assert.AreEqual(auditBefore, await AuditCountAsync(order.Id));
    }

    [TestMethod]
    public async Task CancelOrder_Unknown_Returns404()
    {
        using var client = OrdersApi.Api.CreateUserClient(OrdersPermissions.Write);

        using var response = await client.CancelAsync(Guid.NewGuid(), "\"AAAAAAAAB9E=\"", ct: Ct);

        await HttpAssert.ProblemAsync(HttpStatusCode.NotFound, "order.not-found", response);
    }

    [TestMethod]
    public async Task CancelOrder_EmptyReason_Returns400()
    {
        using var client = OrdersApi.Api.CreateUserClient(OrdersPermissions.Write);
        var (order, etag) = await PlaceAsync(client);

        using var response = await client.CancelAsync(order.Id, etag, reason: "", ct: Ct);

        await HttpAssert.ProblemAsync(HttpStatusCode.BadRequest, code: null, response);
    }

    private async Task<(OrderDto Order, string ETag)> PlaceAsync(HttpClient client)
    {
        using var response = await client.PlaceAsync(ct: Ct);
        await HttpAssert.StatusAsync(HttpStatusCode.Created, response);
        return ((await response.Content.ReadFromJsonAsync<OrderDto>(Ct))!, response.Headers.ETag!.ToString());
    }

    private Task<int> AuditCountAsync(Guid orderId) =>
        OrdersApi.QueryAsync(db => db.AuditEntries.CountAsync(a => a.EntityId == orderId.ToString(), Ct));

    private sealed class CancelBeforeSave(HttpClient winner, Guid id, string etag) : SaveChangesInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            using var response = await winner.CancelAsync(id, etag, "winner", cancellationToken);
            await HttpAssert.StatusAsync(HttpStatusCode.OK, response);
            return result;
        }
    }
}
