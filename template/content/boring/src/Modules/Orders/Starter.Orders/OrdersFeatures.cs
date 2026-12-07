using Starter.Modularity.Features;

namespace Starter.Orders;

internal static class OrdersFeatures
{
    [FeatureFlag(Owner = "orders-team", RemoveBy = "2027-03-31")]
    public const string ExpressCheckout = "Orders.ExpressCheckout";
}
