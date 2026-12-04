namespace Acme.Shop.SystemTests;

public sealed partial class OrderMessagingTests
{
    [TestMethod]
    public async Task OrderPlacedV1_DeliveredAgainToBilling_CreatesOneBillingItem()
    {
        var orderId = await AssertReplayHandledOnceAsync("billing");

        Assert.AreEqual(1, await ScalarAsync<int>(
            "SELECT COUNT(*) FROM billing.Items WHERE Name LIKE @prefix", ("prefix", $"order-{orderId:N}-%")));
    }
}
