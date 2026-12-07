namespace Starter.Orders.Contracts;

public interface IOrdersModule
{
    Task<OrderSummary?> FindOrderAsync(Guid orderId, CancellationToken cancellationToken);
}

public sealed record OrderSummary(Guid OrderId, string Status, decimal Total);
