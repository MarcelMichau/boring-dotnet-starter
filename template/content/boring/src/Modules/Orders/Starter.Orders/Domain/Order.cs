using Starter.Orders.Domain.Events;
using Starter.SharedKernel;

namespace Starter.Orders.Domain;

internal union PlaceOutcome(Order, RuleBrokenError);

internal union CancelOutcome(OrderCancelled, ConflictError);

internal union ConfirmOutcome(OrderConfirmed, ConflictError);

internal union ExpediteOutcome(OrderExpedited, ConflictError);
//#if (workflows)

internal union ShipOutcome(OrderShipped, ConflictError);
//#endif

/// <summary>
/// The Order aggregate root. Invariants live here; behaviour that can fail returns a union (design-solution-layout.md).
/// </summary>
internal sealed class Order : AggregateRoot
{
    private readonly List<OrderLine> _lines = [];

    private Order(OrderId id, string customerReference, string deliveryAddress, DateTimeOffset placedAt)
    {
        Id = id;
        CustomerReference = customerReference;
        DeliveryAddress = deliveryAddress;
        PlacedAt = placedAt;
        Status = OrderStatus.Placed;
    }

    public OrderId Id { get; private set; }

    public string CustomerReference { get; private set; }

    /// <summary>Personal data: never logged, never copied into the audit trail.</summary>
    [PersonalData]
    public string DeliveryAddress { get; private set; }

    public OrderStatus Status { get; private set; }

    public DateTimeOffset PlacedAt { get; private set; }

    public DateTimeOffset? ConfirmedAt { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public string? CancellationReason { get; private set; }

    /// <summary>Express handling, behind the <c>Orders.ExpressCheckout</c> flag.</summary>
    public bool IsExpress { get; private set; }

    /// <summary>
    /// Whether delivery is free: the total reached the free-delivery threshold when the order was placed. Kept, not
    /// computed, so a later change to the threshold (a runtime setting) never rewrites past orders.
    /// </summary>
    public bool FreeDelivery { get; private set; }

    public IReadOnlyList<OrderLine> Lines => _lines;

    public decimal Total => _lines.Sum(line => line.LineTotal);

    public static PlaceOutcome Place(
        string customerReference, string deliveryAddress, IReadOnlyList<NewOrderLine> lines, int maxLines, decimal freeDeliveryThreshold, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(lines);

        if (lines.Count == 0)
        {
            return new RuleBrokenError("orders.no-lines", "An order needs at least one line.");
        }

        if (lines.Count > maxLines)
        {
            return new RuleBrokenError("orders.too-many-lines", $"An order can have at most {maxLines} lines.");
        }

        if (lines.DistinctBy(line => line.Sku, StringComparer.OrdinalIgnoreCase).Count() != lines.Count)
        {
            return new RuleBrokenError("orders.duplicate-sku", "Each SKU may appear on one line only; combine the quantities.");
        }

        var order = new Order(OrderId.New(), customerReference, deliveryAddress, now);
        order._lines.AddRange(lines.Select(line => new OrderLine(line.Sku, line.Quantity, line.UnitPrice)));
        order.FreeDelivery = order.Total >= freeDeliveryThreshold;
        order.Raise(new OrderPlaced(order.Id, customerReference, order.Total, now));
        return order;
    }

    public CancelOutcome Cancel(string reason, DateTimeOffset now)
    {
        if (Status == OrderStatus.Cancelled)
        {
            return AlreadyCancelled();
        }

        Status = OrderStatus.Cancelled;
        CancelledAt = now;
        CancellationReason = reason;

        var cancelled = new OrderCancelled(Id, reason, now);
        Raise(cancelled);
        return cancelled;
    }

    public ConfirmOutcome Confirm(DateTimeOffset now)
    {
        switch (Status)
        {
            case OrderStatus.Cancelled:
                return AlreadyCancelled();
            case OrderStatus.Confirmed:
                return new ConflictError("orders.already-confirmed", $"Order '{Id}' is already confirmed.");
            //#if (workflows)
            case OrderStatus.Shipped:
                return new ConflictError("orders.already-confirmed", $"Order '{Id}' is already confirmed and shipped.");
            //#endif
            case OrderStatus.Placed:
                break;
        }

        Status = OrderStatus.Confirmed;
        ConfirmedAt = now;

        var confirmed = new OrderConfirmed(Id, now);
        Raise(confirmed);
        return confirmed;
    }

    public ExpediteOutcome Expedite(DateTimeOffset now)
    {
        if (Status == OrderStatus.Cancelled)
        {
            return AlreadyCancelled();
        }

        if (IsExpress)
        {
            return new ConflictError("orders.already-expedited", $"Order '{Id}' is already express.");
        }

        IsExpress = true;
        var expedited = new OrderExpedited(Id, now);
        Raise(expedited);
        return expedited;
    }

    //#if (workflows)
    /// <summary>Ships a confirmed order: the last step of the fulfilment workflow.</summary>
    public ShipOutcome Ship(DateTimeOffset now)
    {
        switch (Status)
        {
            case OrderStatus.Cancelled:
                return AlreadyCancelled();
            case OrderStatus.Shipped:
                return new ConflictError("orders.already-shipped", $"Order '{Id}' is already shipped.");
            case OrderStatus.Placed:
                return new ConflictError(NotConfirmedCode, $"Order '{Id}' isn't confirmed yet.");
            case OrderStatus.Confirmed:
                break;
        }

        Status = OrderStatus.Shipped;
        var shipped = new OrderShipped(Id, now);
        Raise(shipped);
        return shipped;
    }

    /// <summary>Shipping before confirmation is refused with this code; the workflow retries it.</summary>
    public const string NotConfirmedCode = "orders.not-confirmed";

    //#endif
    private ConflictError AlreadyCancelled() => new("orders.already-cancelled", $"Order '{Id}' is already cancelled.");
}
