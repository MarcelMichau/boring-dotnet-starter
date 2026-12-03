using System.Net;
using System.Net.Http.Json;
using Aspire.Hosting.Testing;
using Microsoft.Data.SqlClient;
using Starter.Orders.Contracts;

namespace Starter.SystemTests;

/// <summary>
/// The fulfilment workflow on the Durable Task Scheduler emulator (design-testing.md, layer 3): a placed order is
/// confirmed by the consumer, which starts <c>FulfilOrderOrchestration</c>; its activity ships the order, audited on
/// behalf of the person who placed it.
/// </summary>
[TestClass]
public sealed class OrderWorkflowTests
{
    public TestContext TestContext { get; set; } = null!;

    private CancellationToken Ct => TestContext.CancellationToken;

    [TestMethod]
    public async Task PlaceOrder_FulfilmentWorkflow_ShipsTheOrderOnceOnBehalfOfTheCustomer()
    {
        var customer = Guid.NewGuid().ToString();
        var orderId = await PlaceOrderAsync(customer);

        await AppFixture.EventuallyAsync(
            async () => await ScalarAsync<string>("SELECT Status FROM orders.Orders WHERE Id = @id", orderId) == "Shipped",
            "the fulfilment workflow to ship the order", Ct);

        Assert.AreEqual(1, await ScalarAsync<int>(
            "SELECT COUNT(*) FROM orders.AuditEntries WHERE EntityId = @id AND Action = 'orders.order.shipped' AND OnBehalfOfId = @customer",
            orderId, customer));
    }

    private async Task<Guid> PlaceOrderAsync(string customer)
    {
        using var client = AppFixture.UserClient(customer, OrdersPermissions.Write);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/orders")
        {
            Content = JsonContent.Create(new { customerReference = "workflow-test", deliveryAddress = "1 Test Street", lines = new[] { new { sku = "SKU-1", quantity = 1, unitPrice = 9.5m } } }),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var response = await client.SendAsync(request, Ct);
        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<Created>(Ct))!.Id;
    }

    private async Task<T> ScalarAsync<T>(string sql, Guid id, string? customer = null)
    {
        await using var connection = new SqlConnection(await AppFixture.App.GetConnectionStringAsync("app-db", Ct));
        await connection.OpenAsync(Ct);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", sql.Contains("EntityId", StringComparison.Ordinal) ? id.ToString() : id);
        if (customer is not null)
        {
            command.Parameters.AddWithValue("customer", customer);
        }

        var result = await command.ExecuteScalarAsync(Ct);
        return result is null or DBNull ? default! : (T)result;
    }

    private sealed record Created(Guid Id);
}
