using Starter.Orders.Domain;

namespace Starter.Orders.Tests;

/// <summary>Test data builder for orders (design-testing.md).</summary>
internal sealed class OrderBuilder
{
    public static readonly DateTimeOffset PlacedAt = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private readonly List<Func<Order, object?>> _steps = [];

    public static OrderBuilder Placed() => new();

    public static OrderBuilder Cancelled() => new OrderBuilder().Then(order => order.Cancel("test", PlacedAt.AddMinutes(1)).Value);

    public static OrderBuilder Confirmed() => new OrderBuilder().Then(order => order.Confirm(PlacedAt.AddMinutes(1)).Value);

    public static OrderBuilder Expedited() => new OrderBuilder().Then(order => order.Expedite(PlacedAt.AddMinutes(1)).Value);

    public Order Build()
    {
        var order = (Order)Order.Place("CUST-1", "1 Long Street", [new("SKU-1", 1, 10m)], maxLines: 10, freeDeliveryThreshold: 500m, PlacedAt).Value!;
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
