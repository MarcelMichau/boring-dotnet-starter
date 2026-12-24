using Starter.Orders.Domain;

namespace Starter.Orders.Tests;

internal sealed class OrderBuilder
{
    private static readonly DateTimeOffset s_placedAt = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private readonly List<Func<Order, object?>> _steps = [];

    public static OrderBuilder Placed() => new();

    public static OrderBuilder Cancelled() => new OrderBuilder().Then(order => order.Cancel("test", s_placedAt.AddMinutes(1)).Value);

    public static OrderBuilder Confirmed() => new OrderBuilder().Then(order => order.Confirm(s_placedAt.AddMinutes(1)).Value);

    //#if (workflows)
    public static OrderBuilder Shipped() => Confirmed().Then(order => order.Ship(s_placedAt.AddMinutes(2)).Value);

    //#endif
    public static OrderBuilder Expedited() => new OrderBuilder().Then(order => order.Expedite(s_placedAt.AddMinutes(1)).Value);

    public Order Build()
    {
        var order = (Order)Order.Place("CUST-1", "1 Long Street", [new("SKU-1", 1, 10m)], maxLines: 10, freeDeliveryThreshold: 500m, s_placedAt).Value!;
        foreach (var step in _steps)
        {
            step(order);
        }

        order.ClearDomainEvents();
        return order;
    }

    private OrderBuilder Then(Func<Order, object?> step)
    {
        _steps.Add(step);
        return this;
    }
}
