using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Starter.Orders.Contracts;
using Starter.Orders.Contracts.IntegrationEvents;
using Starter.Orders.Domain;
using Starter.Testing;

namespace Starter.Orders.IntegrationTests;

[TestClass]
public sealed class PlaceOrderTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task PlaceOrder_ValidRequest_Returns201WithLocationETagAndOrder()
    {
        using var client = OrdersApi.Api.CreateUserClient(OrdersPermissions.Write);

        using var response = await client.PlaceAsync(OrderRequests.NewOrder(lines: 2), ct: TestContext.CancellationToken);

        await HttpAssert.StatusAsync(HttpStatusCode.Created, response);
        var order = await response.Content.ReadFromJsonAsync<OrderDto>(TestContext.CancellationToken);
        Assert.IsNotNull(order);
        Assert.AreEqual("Placed", order.Status);
        Assert.AreEqual(41.00m, order.Total);
        Assert.AreEqual($"/v1/orders/{order.Id}", response.Headers.Location?.OriginalString);
        Assert.IsNotNull(response.Headers.ETag);
        Assert.IsTrue(await OrdersApi.QueryAsync(db => db.Orders.AnyAsync(o => o.Id == new OrderId(order.Id), TestContext.CancellationToken)));
    }

    [TestMethod]
    public async Task PlaceOrder_NumberSentAsString_Returns400()
    {
        using var client = OrdersApi.Api.CreateUserClient(OrdersPermissions.Write);
        var body = new
        {
            customerReference = "CUST-42",
            deliveryAddress = "1 Long Street, Cape Town",
            lines = new[] { new { sku = "SKU-1", quantity = "2", unitPrice = 10.25m } },
        };

        using var response = await client.PlaceAsync(body, ct: TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [TestMethod]
    public async Task PlaceOrder_ValidRequest_WritesOrderPlacedV1ToTheOutbox()
    {
        var caller = ApiFactory.NewObjectId();
        using var client = OrdersApi.Api.CreateUserClientAs(caller, OrdersPermissions.Write);

        using var response = await client.PlaceAsync(ct: TestContext.CancellationToken);

        var order = (await response.Content.ReadFromJsonAsync<OrderDto>(TestContext.CancellationToken))!;
        var outbox = await OrdersApi.QueryAsync(db => db.OutboxMessages.SingleAsync(m => m.OrderingKey == order.Id.ToString(), TestContext.CancellationToken));
        Assert.AreEqual(OrderPlacedV1.Subject, outbox.Type);
        Assert.AreEqual(caller, outbox.InitiatedBy);
        Assert.IsNull(outbox.SentAt);
        Assert.IsNotNull(outbox.TraceParent);
        var payload = JsonSerializer.Deserialize(outbox.Payload, OrdersIntegrationEventsJsonContext.Default.OrderPlacedV1)!;
        Assert.AreEqual(order.Id, payload.OrderId);
        Assert.AreEqual(order.Total, payload.Total);
    }

    [TestMethod]
    public async Task PlaceOrder_ValidRequest_WritesAuditEntryWithoutPersonalDataValues()
    {
        var caller = ApiFactory.NewObjectId();
        using var client = OrdersApi.Api.CreateUserClientAs(caller, OrdersPermissions.Write);

        using var response = await client.PlaceAsync(ct: TestContext.CancellationToken);

        var order = (await response.Content.ReadFromJsonAsync<OrderDto>(TestContext.CancellationToken))!;
        var audit = await OrdersApi.QueryAsync(db => db.AuditEntries.SingleAsync(a => a.EntityId == order.Id.ToString(), TestContext.CancellationToken));
        Assert.AreEqual("orders.order.placed", audit.Action);
        Assert.AreEqual(nameof(Order), audit.EntityType);
        Assert.AreEqual(caller, audit.ActorId);
        Assert.AreEqual("user", audit.ActorType);
        Assert.AreEqual(TestTokens.ClientAppId, audit.ClientAppId);
        Assert.IsNull(audit.OnBehalfOfId);

        var changes = JsonElement.Parse(audit.Changes).EnumerateArray().ToList();
        var status = changes.Single(c => c.GetProperty("property").GetString() == "Status");
        Assert.AreEqual("Placed", status.GetProperty("to").GetString());
        var address = changes.Single(c => c.GetProperty("property").GetString() == "DeliveryAddress");
        Assert.IsTrue(address.GetProperty("changed").GetBoolean());
        Assert.IsFalse(address.TryGetProperty("to", out _), "Classified values never reach the audit trail.");
        Assert.DoesNotContain(order.DeliveryAddress, audit.Changes);
        Assert.IsTrue(changes.Any(c => c.GetProperty("property").GetString() == "Lines.Sku"), "Owned lines are part of the aggregate's changes.");
        Assert.IsFalse(changes.Any(c => c.GetProperty("property").GetString() == "RowVersion"), "[NotAudited] properties are left out.");
    }

    [TestMethod]
    public async Task PlaceOrder_InvalidShape_Returns400WithFieldErrors()
    {
        using var client = OrdersApi.Api.CreateUserClient(OrdersPermissions.Write);
        var body = new { customerReference = "", deliveryAddress = "x", lines = new[] { new { sku = "SKU-1", quantity = 0, unitPrice = 1m } } };

        using var response = await client.PlaceAsync(body, ct: TestContext.CancellationToken);

        var problem = await HttpAssert.ProblemAsync(HttpStatusCode.BadRequest, code: null, response);
        var errors = problem.GetProperty("errors").EnumerateObject().Select(e => e.Name).ToList();
        Assert.IsTrue(errors.Any(e => e.Contains("CustomerReference", StringComparison.OrdinalIgnoreCase)), string.Join(", ", errors));
        Assert.IsTrue(errors.Any(e => e.Contains("Quantity", StringComparison.OrdinalIgnoreCase)), string.Join(", ", errors));
    }

    [TestMethod]
    [DataRow("9.999", HttpStatusCode.BadRequest)]
    [DataRow("9.990", HttpStatusCode.Created)]
    public async Task PlaceOrder_UnitPrice_AllowsTwoDecimalPlaces(string unitPrice, HttpStatusCode expected)
    {
        using var client = OrdersApi.Api.CreateUserClient(OrdersPermissions.Write);
        var price = decimal.Parse(unitPrice, CultureInfo.InvariantCulture);
        var body = new { customerReference = "CUST-1", deliveryAddress = "x", lines = new[] { new { sku = "SKU-1", quantity = 1, unitPrice = price } } };

        using var response = await client.PlaceAsync(body, ct: TestContext.CancellationToken);

        Assert.AreEqual(expected, response.StatusCode);
        if (expected == HttpStatusCode.BadRequest)
        {
            var problem = await HttpAssert.ProblemAsync(expected, code: null, response);
            var error = problem.GetProperty("errors").EnumerateObject().Single();
            StringAssert.EndsWith(error.Name, "UnitPrice", StringComparison.OrdinalIgnoreCase);
        }
    }

    [TestMethod]
    public async Task PlaceOrder_SameSkuTwice_Returns422WithStableCode()
    {
        using var client = OrdersApi.Api.CreateUserClient(OrdersPermissions.Write);
        var body = new
        {
            customerReference = "CUST-1",
            deliveryAddress = "x",
            lines = new[] { new { sku = "SKU-1", quantity = 1, unitPrice = 1m }, new { sku = "SKU-1", quantity = 2, unitPrice = 1m } },
        };

        using var response = await client.PlaceAsync(body, ct: TestContext.CancellationToken);

        await HttpAssert.ProblemAsync(HttpStatusCode.UnprocessableEntity, "orders.duplicate-sku", response);
    }

    [TestMethod]
    public async Task PlaceOrder_MoreLinesThanConfigured_Returns422()
    {
        using var client = OrdersApi.Api.CreateUserClient(OrdersPermissions.Write);

        using var response = await client.PlaceAsync(OrderRequests.NewOrder(lines: 51), ct: TestContext.CancellationToken);

        await HttpAssert.ProblemAsync(HttpStatusCode.UnprocessableEntity, "orders.too-many-lines", response);
    }
}
