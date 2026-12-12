using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FeatureManagement;
using Starter.Orders.Contracts;
using Starter.Testing;

namespace Starter.Orders.IntegrationTests;

[TestClass]
public sealed class FeatureFlagTests
{
    private const string Flag = "feature_management:feature_flags:0";

    public TestContext TestContext { get; set; } = null!;

    private CancellationToken Ct => TestContext.CancellationToken;

    [TestMethod]
    public async Task UndefinedFlag_IsEnabledAsync_IsOff()
    {
        await using var scope = OrdersApi.Api.Services.CreateAsyncScope();
        var features = scope.ServiceProvider.GetRequiredService<IVariantFeatureManager>();

        Assert.IsFalse(await features.IsEnabledAsync("Orders.NeverDefined", Ct));
    }

    [TestMethod]
    public async Task ExpediteOrder_FlagUndefined_Returns404()
    {
        using var client = OrdersApi.Api.CreateUserClient(OrdersPermissions.Write);
        var (order, etag) = await PlaceAsync(client);

        using var response = await ExpediteAsync(client, order.Id, etag);

        await HttpAssert.ProblemAsync(HttpStatusCode.NotFound, code: null, response);
    }

    [TestMethod]
    public async Task ExpediteOrder_FlagOn_SwitchesToExpressAndAuditsIt()
    {
        await using var api = WithFlag(new() { [$"{Flag}:enabled"] = "true" });
        using var client = api.CreateUserClient(OrdersPermissions.Write);
        var (order, etag) = await PlaceAsync(client);

        using var response = await ExpediteAsync(client, order.Id, etag);

        await HttpAssert.StatusAsync(HttpStatusCode.OK, response);
        Assert.IsTrue((await response.Content.ReadFromJsonAsync<ExpressDto>(Ct))!.IsExpress);
        Assert.AreNotEqual(etag, response.Headers.ETag?.ToString());
        Assert.IsTrue(await OrdersApi.QueryAsync(db => db.AuditEntries.AnyAsync(a => a.EntityId == order.Id.ToString() && a.Action == "orders.order.expedited", Ct)));
    }

    [TestMethod]
    public async Task ExpediteOrder_StaleETagOnCancelledOrder_Returns412BeforeCheckingOrderStatus()
    {
        await using var api = WithFlag(new() { [$"{Flag}:enabled"] = "true" });
        using var client = api.CreateUserClient(OrdersPermissions.Write);
        var (order, etag) = await PlaceAsync(client);
        using var cancelled = await client.CancelAsync(order.Id, etag, ct: Ct);
        await HttpAssert.StatusAsync(HttpStatusCode.OK, cancelled);

        using var response = await ExpediteAsync(client, order.Id, etag);

        await HttpAssert.ProblemAsync(HttpStatusCode.PreconditionFailed, "order.precondition-failed", response);
    }

    [TestMethod]
    public async Task ExpediteOrder_FlagOnWithoutIfMatch_Returns428()
    {
        await using var api = WithFlag(new() { [$"{Flag}:enabled"] = "true" });
        using var client = api.CreateUserClient(OrdersPermissions.Write);
        var (order, _) = await PlaceAsync(client);

        using var response = await ExpediteAsync(client, order.Id, ifMatch: null);

        await HttpAssert.ProblemAsync(HttpStatusCode.PreconditionRequired, "concurrency.if-match-required", response);
    }

    [TestMethod]
    public async Task ExpediteOrder_FlagTargetsOneUser_OnlyThatUserGetsIt()
    {
        var targeted = ApiFactory.NewObjectId();
        await using var api = WithTargeting(new() { [$"{Flag}:conditions:client_filters:0:parameters:Audience:Users:0"] = targeted });
        using var alice = api.CreateUserClientAs(targeted, OrdersPermissions.Write);
        using var bob = api.CreateUserClient(OrdersPermissions.Write);
        var (aliceOrder, aliceETag) = await PlaceAsync(alice);
        var (bobOrder, bobETag) = await PlaceAsync(bob);

        using var forAlice = await ExpediteAsync(alice, aliceOrder.Id, aliceETag);
        using var forBob = await ExpediteAsync(bob, bobOrder.Id, bobETag);

        await HttpAssert.StatusAsync(HttpStatusCode.OK, forAlice);
        await HttpAssert.StatusAsync(HttpStatusCode.NotFound, forBob);
    }

    [TestMethod]
    public async Task ExpediteOrder_FlagTargetsAnAppRole_ServicesWithTheRoleGetIt()
    {
        const string Role = "Orders.Write.All";
        await using var api = WithTargeting(new()
        {
            [$"{Flag}:conditions:client_filters:0:parameters:Audience:Groups:0:Name"] = Role,
            [$"{Flag}:conditions:client_filters:0:parameters:Audience:Groups:0:RolloutPercentage"] = "100",
        });
        using var service = api.CreateServiceClient(Role);
        using var user = api.CreateUserClient(OrdersPermissions.Write);
        var (serviceOrder, serviceETag) = await PlaceAsync(service);
        var (userOrder, userETag) = await PlaceAsync(user);

        using var forService = await ExpediteAsync(service, serviceOrder.Id, serviceETag);
        using var forUser = await ExpediteAsync(user, userOrder.Id, userETag);

        await HttpAssert.StatusAsync(HttpStatusCode.OK, forService);
        await HttpAssert.StatusAsync(HttpStatusCode.NotFound, forUser);
    }

    private static ApiFactory WithFlag(Dictionary<string, string?> flag) =>
        new(OrdersApi.Sql.Settings.Concat(flag).Append(new($"{Flag}:id", "Orders.ExpressCheckout")).ToDictionary());

    private static ApiFactory WithTargeting(Dictionary<string, string?> audience) =>
        WithFlag(new Dictionary<string, string?>(audience)
        {
            [$"{Flag}:enabled"] = "true",
            [$"{Flag}:conditions:client_filters:0:name"] = "Microsoft.Targeting",
            [$"{Flag}:conditions:client_filters:0:parameters:Audience:DefaultRolloutPercentage"] = "0",
        });

    private async Task<(OrderDto Order, string ETag)> PlaceAsync(HttpClient client)
    {
        using var response = await client.PlaceAsync(ct: Ct);
        await HttpAssert.StatusAsync(HttpStatusCode.Created, response);
        return ((await response.Content.ReadFromJsonAsync<OrderDto>(Ct))!, response.Headers.ETag!.ToString());
    }

    private async Task<HttpResponseMessage> ExpediteAsync(HttpClient client, Guid id, string? ifMatch)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/v1/orders/{id}/expedite");
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return await client.SendAsync(request, Ct);
    }

    private sealed record ExpressDto(Guid Id, bool IsExpress);
}
