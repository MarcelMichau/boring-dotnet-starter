using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Starter.Orders.Contracts;
using Starter.Testing;

namespace Starter.Orders.IntegrationTests;

[TestClass]
public sealed class FreeDeliveryTests
{
    private const string ThresholdKey = "Runtime:Orders:FreeDeliveryThreshold";

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow(1, false)]
    [DataRow(2, true)]
    [DataRow(3, true)]
    public async Task PlaceOrder_TotalAgainstThreshold_FreeDeliveryInTheResponse(int lines, bool expected)
    {
        await using var api = ApiWithThreshold("41.00");

        Assert.AreEqual(expected, await PlaceAsync(api, lines));
    }

    [TestMethod]
    public async Task PlaceOrder_ThresholdEditedAtRuntime_NewValueAppliesAndAnInvalidEditKeepsTheLastValidValue()
    {
        await using var api = ApiWithThreshold("1000");
        Assert.IsFalse(await PlaceAsync(api, lines: 2), "41.00 is below the starting threshold of 1000.");

        Edit(api, "40");
        Assert.IsTrue(await PlaceAsync(api, lines: 2), "the edited threshold (40) applies without a restart");

        Edit(api, "-5");
        Assert.IsTrue(await PlaceAsync(api, lines: 2), "an invalid edit keeps the last valid threshold (40)");

        Edit(api, "not a number");
        Assert.IsTrue(await PlaceAsync(api, lines: 2), "an unreadable edit keeps the last valid threshold (40)");
    }

    private static ApiFactory ApiWithThreshold(string threshold) =>
        new(new Dictionary<string, string?>(OrdersApi.Sql.Settings) { [ThresholdKey] = threshold });

    private static void Edit(ApiFactory api, string threshold)
    {
        var configuration = (IConfigurationRoot)api.Services.GetRequiredService<IConfiguration>();
        configuration[ThresholdKey] = threshold;
        configuration.Reload();
    }

    private async Task<bool> PlaceAsync(ApiFactory api, int lines)
    {
        using var client = api.CreateUserClient(OrdersPermissions.Write);
        using var response = await client.PlaceAsync(OrderRequests.NewOrder(lines), ct: TestContext.CancellationToken);
        await HttpAssert.StatusAsync(HttpStatusCode.Created, response);
        return (await response.Content.ReadFromJsonAsync<OrderDto>(TestContext.CancellationToken))!.FreeDelivery;
    }
}
