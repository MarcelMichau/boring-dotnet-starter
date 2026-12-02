using Starter.Modularity.Features;

namespace Starter.Orders;

/// <summary>
/// The module's feature flags: <c>&lt;Module&gt;.&lt;Feature&gt;</c>, each with an owner and a removal date. A missing flag is
/// off, so code must be correct with the flag off. Removal: delete the code path, deploy, then delete the flag.
/// </summary>
internal static class OrdersFeatures
{
    /// <summary>Gates <c>POST /v1/orders/{id}/expedite</c>.</summary>
    [FeatureFlag(Owner = "orders-team", RemoveBy = "2027-03-31")]
    public const string ExpressCheckout = "Orders.ExpressCheckout";
}
