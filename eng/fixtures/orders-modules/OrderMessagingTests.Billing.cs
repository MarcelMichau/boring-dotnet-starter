using System.Net;
using Microsoft.AspNetCore.Http;

namespace Acme.Shop.SystemTests;

public static partial class AppFixture
{
    internal static int RateRequests;

    static partial void ConfigureStubs(IDictionary<string, RequestDelegate> stubs)
    {
        stubs["labels"] = _ => throw new InvalidOperationException("No label calls expected.");
        stubs["rates"] = async context =>
        {
            if (context.Request.Path != "/today" || context.Request.Method != "GET")
            {
                context.Response.StatusCode = 404;
                return;
            }

            Interlocked.Increment(ref RateRequests);
            await context.Response.WriteAsync("daily", context.RequestAborted);
        };
    }
}

public sealed partial class OrderMessagingTests
{
    [TestMethod]
    public async Task OrderPlacedV1_DeliveredAgainToBilling_CreatesOneBillingItem()
    {
        using var client = AppFixture.UserClient(Guid.NewGuid().ToString(), "Billing.Write");
        client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var response = await client.PostAsync(new Uri("/v1/billing/rates", UriKind.Relative), null, Ct);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync(Ct));
        Assert.AreEqual(1, AppFixture.RateRequests);
        Assert.AreEqual(0, await AppFixture.RunJobAsync("refresh-rates", Ct));
        Assert.AreEqual(2, AppFixture.RateRequests, "Two reads in a fresh job share one cache entry.");

        var orderId = await AssertReplayHandledOnceAsync("billing");

        Assert.AreEqual(1, await ScalarAsync<int>(
            "SELECT COUNT(*) FROM billing.Items WHERE Name LIKE @prefix", ("prefix", $"order-{orderId:N}-%")));
    }
}
