using Microsoft.Extensions.Time.Testing;
using Starter.Orders.Domain;
using Starter.Orders.Domain.Events;
using Starter.SharedKernel;

namespace Starter.Orders.Tests;

[TestClass]
public sealed class OrderTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 1, 9, 30, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _clock = new(s_now);

    [TestMethod]
    public void Place_ValidLines_IsPlacedAndRaisesOrderPlaced()
    {
        var outcome = Order.Place("CUST-1", "1 Long Street, Cape Town", [new("SKU-1", 2, 10.50m), new("SKU-2", 1, 4m)], maxLines: 10, freeDeliveryThreshold: 500m, _clock.GetUtcNow());

        var order = (Order)outcome.Value!;
        Assert.AreEqual(OrderStatus.Placed, order.Status);
        Assert.AreEqual(25.00m, order.Total);
        Assert.AreEqual(s_now, order.PlacedAt);
        var placed = (OrderPlaced)order.DomainEvents.Single();
        Assert.AreEqual(order.Id, placed.OrderId);
        Assert.AreEqual("orders.order.placed", placed.AuditAction);
    }

    [TestMethod]
    [DataRow(25.01, false)]
    [DataRow(25.00, true)]
    [DataRow(24.99, true)]
    public void Place_TotalAgainstFreeDeliveryThreshold_FreeDeliveryFromTotal(double threshold, bool expected)
    {
        var outcome = Order.Place("CUST-1", "address", [new("SKU-1", 2, 10.50m), new("SKU-2", 1, 4m)], maxLines: 10,
            freeDeliveryThreshold: (decimal)threshold, _clock.GetUtcNow());

        Assert.AreEqual(expected, ((Order)outcome.Value!).FreeDelivery);
    }

    [TestMethod]
    [DataRow(0, "orders.no-lines")]
    [DataRow(4, "orders.too-many-lines")]
    public void Place_LineCountOutsideLimits_ReturnsRuleBroken(int lineCount, string expectedCode)
    {
        var lines = Enumerable.Range(1, lineCount).Select(i => new NewOrderLine($"SKU-{i}", 1, 1m)).ToList();

        var outcome = Order.Place("CUST-1", "address", lines, maxLines: 3, freeDeliveryThreshold: 500m, _clock.GetUtcNow());

        Assert.AreEqual(expectedCode, Assert.IsInstanceOfType<RuleBrokenError>(outcome.Value).Code);
    }

    [TestMethod]
    public void Place_SameSkuTwice_ReturnsRuleBroken()
    {
        var outcome = Order.Place("CUST-1", "address", [new("SKU-1", 1, 1m), new("SKU-1", 2, 1m)], maxLines: 10, freeDeliveryThreshold: 500m, _clock.GetUtcNow());

        Assert.AreEqual("orders.duplicate-sku", Assert.IsInstanceOfType<RuleBrokenError>(outcome.Value).Code);
    }

    [TestMethod]
    public void Cancel_WhenPlaced_IsCancelledAndRaisesOrderCancelledWithReason()
    {
        var order = OrderBuilder.Placed().Build();

        var outcome = order.Cancel("changed my mind", _clock.GetUtcNow());

        Assert.IsInstanceOfType<OrderCancelled>(outcome.Value);
        Assert.AreEqual(OrderStatus.Cancelled, order.Status);
        Assert.AreEqual(s_now, order.CancelledAt);
        Assert.AreEqual("changed my mind", order.CancellationReason);
        var cancelled = (OrderCancelled)order.DomainEvents.Single();
        Assert.AreEqual("orders.order.cancelled", cancelled.AuditAction);
        Assert.AreEqual("changed my mind", ((IDomainEvent)cancelled).AuditReason);
    }

    [TestMethod]
    public void Cancel_WhenAlreadyCancelled_ReturnsConflictAndRaisesNothing()
    {
        var order = OrderBuilder.Cancelled().Build();

        var outcome = order.Cancel("again", _clock.GetUtcNow());

        Assert.AreEqual("orders.already-cancelled", Assert.IsInstanceOfType<ConflictError>(outcome.Value).Code);
        Assert.IsEmpty(order.DomainEvents);
    }

    [TestMethod]
    public void Cancel_WhenConfirmed_IsCancelled()
    {
        var order = OrderBuilder.Confirmed().Build();

        var outcome = order.Cancel("customer called", _clock.GetUtcNow());

        Assert.IsInstanceOfType<OrderCancelled>(outcome.Value);
        Assert.AreEqual(OrderStatus.Cancelled, order.Status);
    }

    [TestMethod]
    public void Confirm_WhenPlaced_IsConfirmedAndRaisesOrderConfirmed()
    {
        var order = OrderBuilder.Placed().Build();

        var outcome = order.Confirm(_clock.GetUtcNow());

        Assert.IsInstanceOfType<OrderConfirmed>(outcome.Value);
        Assert.AreEqual(OrderStatus.Confirmed, order.Status);
        Assert.AreEqual(s_now, order.ConfirmedAt);
        Assert.AreEqual("orders.order.confirmed", ((OrderConfirmed)order.DomainEvents.Single()).AuditAction);
    }

    [TestMethod]
    [DataRow("cancelled", "orders.already-cancelled")]
    [DataRow("confirmed", "orders.already-confirmed")]
    public void Confirm_WhenNotPlaced_ReturnsConflict(string state, string expectedCode)
    {
        var order = (state == "cancelled" ? OrderBuilder.Cancelled() : OrderBuilder.Confirmed()).Build();

        var outcome = order.Confirm(_clock.GetUtcNow());

        Assert.AreEqual(expectedCode, Assert.IsInstanceOfType<ConflictError>(outcome.Value).Code);
        Assert.IsEmpty(order.DomainEvents);
    }

    [TestMethod]
    public void Expedite_WhenPlaced_IsExpressAndRaisesOrderExpedited()
    {
        var order = OrderBuilder.Placed().Build();

        var outcome = order.Expedite(_clock.GetUtcNow());

        Assert.IsInstanceOfType<OrderExpedited>(outcome.Value);
        Assert.IsTrue(order.IsExpress);
        Assert.AreEqual("orders.order.expedited", ((OrderExpedited)order.DomainEvents.Single()).AuditAction);
    }

    [TestMethod]
    [DataRow("cancelled", "orders.already-cancelled")]
    [DataRow("expedited", "orders.already-expedited")]
    public void Expedite_WhenCancelledOrAlreadyExpress_ReturnsConflict(string state, string expectedCode)
    {
        var order = (state == "cancelled" ? OrderBuilder.Cancelled() : OrderBuilder.Expedited()).Build();

        var outcome = order.Expedite(_clock.GetUtcNow());

        Assert.AreEqual(expectedCode, Assert.IsInstanceOfType<ConflictError>(outcome.Value).Code);
        Assert.IsEmpty(order.DomainEvents);
    }
    //#if (workflows)

    [TestMethod]
    public void Ship_WhenConfirmed_IsShippedAndRaisesOrderShipped()
    {
        var order = OrderBuilder.Confirmed().Build();

        var outcome = order.Ship(_clock.GetUtcNow());

        Assert.IsInstanceOfType<OrderShipped>(outcome.Value);
        Assert.AreEqual(OrderStatus.Shipped, order.Status);
        Assert.AreEqual("orders.order.shipped", ((OrderShipped)order.DomainEvents[^1]).AuditAction);
    }

    [TestMethod]
    [DataRow("placed", Order.NotConfirmedCode)]
    [DataRow("cancelled", "orders.already-cancelled")]
    public void Ship_WhenNotConfirmed_ReturnsConflict(string state, string expectedCode)
    {
        var order = (state == "placed" ? OrderBuilder.Placed() : OrderBuilder.Cancelled()).Build();
        var raised = order.DomainEvents.Count;

        var outcome = order.Ship(_clock.GetUtcNow());

        Assert.AreEqual(expectedCode, Assert.IsInstanceOfType<ConflictError>(outcome.Value).Code);
        Assert.HasCount(raised, order.DomainEvents);
    }

    [TestMethod]
    public void Cancel_WhenShipped_ReturnsConflictAndRaisesNothing()
    {
        var order = OrderBuilder.Shipped().Build();

        var outcome = order.Cancel("changed my mind", _clock.GetUtcNow());

        Assert.AreEqual("orders.already-shipped", Assert.IsInstanceOfType<ConflictError>(outcome.Value).Code);
        Assert.AreEqual(OrderStatus.Shipped, order.Status);
        Assert.IsEmpty(order.DomainEvents);
    }

    [TestMethod]
    public void Expedite_WhenShipped_ReturnsConflictAndRaisesNothing()
    {
        var order = OrderBuilder.Shipped().Build();

        var outcome = order.Expedite(_clock.GetUtcNow());

        Assert.AreEqual("orders.already-shipped", Assert.IsInstanceOfType<ConflictError>(outcome.Value).Code);
        Assert.IsFalse(order.IsExpress);
        Assert.IsEmpty(order.DomainEvents);
    }
    //#endif
}
