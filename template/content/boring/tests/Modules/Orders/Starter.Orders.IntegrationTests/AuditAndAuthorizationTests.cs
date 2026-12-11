using System.Net;
using System.Text.Json;
using Starter.Orders.Contracts;
using Starter.Testing;

namespace Starter.Orders.IntegrationTests;

[TestClass]
public sealed class AuditAndAuthorizationTests
{
    public TestContext TestContext { get; set; } = null!;

    private CancellationToken Ct => TestContext.CancellationToken;

    [TestMethod]
    public async Task OrderEndpoints_AuthorizationMatrix_HoldsForUsersAndServices()
    {
        var failures = await AuthorizationMatrix.RunAsync(OrdersApi.Api, "/orders", Ct);

        DescribeFailures(failures);
    }

    [TestMethod]
    public async Task GetOrderAudit_AfterPlaceAndCancel_ReturnsEntriesNewestFirstInPages()
    {
        using var writer = OrdersApi.Api.CreateUserClient(OrdersPermissions.Write);
        using var auditor = OrdersApi.Api.CreateClient(TestCaller.User(OrdersPermissions.AuditRead) with { UserRoles = [OrdersRoles.Auditor] });
        using var placed = await writer.PlaceAsync(ct: Ct);
        var order = (await placed.Content.ReadFromJsonAsync<OrderDto>(Ct))!;
        using var cancelled = await writer.CancelAsync(order.Id, placed.Headers.ETag!.ToString(), ct: Ct);
        await HttpAssert.StatusAsync(HttpStatusCode.OK, cancelled);

        using var firstPage = await auditor.GetAsync(new Uri($"/v1/orders/{order.Id}/audit?limit=1", UriKind.Relative), Ct);
        await HttpAssert.StatusAsync(HttpStatusCode.OK, firstPage);
        var first = JsonElement.Parse(await firstPage.Content.ReadAsStringAsync(Ct));
        var cursor = first.GetProperty("nextCursor").GetString();
        using var secondPage = await auditor.GetAsync(new Uri($"/v1/orders/{order.Id}/audit?limit=1&cursor={cursor}", UriKind.Relative), Ct);
        var second = JsonElement.Parse(await secondPage.Content.ReadAsStringAsync(Ct));

        Assert.AreEqual("orders.order.cancelled", first.GetProperty("items")[0].GetProperty("action").GetString());
        Assert.AreEqual("orders.order.placed", second.GetProperty("items")[0].GetProperty("action").GetString());
        Assert.AreEqual(JsonValueKind.Null, second.GetProperty("nextCursor").ValueKind);
        Assert.AreEqual(JsonValueKind.Array, first.GetProperty("items")[0].GetProperty("changes").ValueKind);
    }

    [TestMethod]
    public async Task GetOrderAudit_DataPermissionOnly_Returns403()
    {
        using var reader = OrdersApi.Api.CreateUserClient(OrdersPermissions.Read, OrdersPermissions.Write);

        using var response = await reader.GetAsync(new Uri($"/v1/orders/{Guid.NewGuid()}/audit", UriKind.Relative), Ct);

        await HttpAssert.ProblemAsync(HttpStatusCode.Forbidden, code: null, response);
    }

    [TestMethod]
    public async Task GetOrderAudit_AuditScopeWithoutAuditorRole_Returns403()
    {
        using var user = OrdersApi.Api.CreateUserClient(OrdersPermissions.AuditRead);

        using var response = await user.GetAsync(new Uri($"/v1/orders/{Guid.NewGuid()}/audit", UriKind.Relative), Ct);

        await HttpAssert.ProblemAsync(HttpStatusCode.Forbidden, code: null, response);
    }

    [TestMethod]
    public async Task GetOrderAudit_UnknownOrder_Returns404()
    {
        using var auditor = OrdersApi.Api.CreateServiceClient(Modularity.Permissions.AppRoleFor(OrdersPermissions.AuditRead));

        using var response = await auditor.GetAsync(new Uri($"/v1/orders/{Guid.NewGuid()}/audit", UriKind.Relative), Ct);

        await HttpAssert.ProblemAsync(HttpStatusCode.NotFound, "order.not-found", response);
    }

    [TestMethod]
    [DataRow("limit=0", "limit")]
    [DataRow("limit=101", "limit")]
    [DataRow("cursor=not-a-cursor", "cursor")]
    public async Task GetOrderAudit_BadPaging_Returns400WithTheField(string query, string field)
    {
        using var auditor = OrdersApi.Api.CreateClient(TestCaller.User(OrdersPermissions.AuditRead) with { UserRoles = [OrdersRoles.Auditor] });

        using var response = await auditor.GetAsync(new Uri($"/v1/orders/{Guid.NewGuid()}/audit?{query}", UriKind.Relative), Ct);

        var problem = await HttpAssert.ProblemAsync(HttpStatusCode.BadRequest, code: null, response);
        Assert.IsTrue(problem.GetProperty("errors").TryGetProperty(field, out _), problem.ToString());
    }

    private static void DescribeFailures(IReadOnlyList<string> failures)
    {
        if (failures.Count > 0)
        {
            Assert.Fail(string.Join(Environment.NewLine, failures));
        }
    }
}
