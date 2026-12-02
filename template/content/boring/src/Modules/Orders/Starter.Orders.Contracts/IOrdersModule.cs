namespace Starter.Orders.Contracts;

/// <summary>The synchronous read API other modules may call in-process.</summary>
public interface IOrdersModule
{
    Task<OrderSummary?> FindOrderAsync(Guid orderId, CancellationToken cancellationToken);
}

/// <summary>What other modules may know about an order.</summary>
public sealed record OrderSummary(Guid OrderId, string Status, decimal Total);
