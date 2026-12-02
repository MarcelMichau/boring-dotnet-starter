namespace Starter.Orders.Domain;

/// <summary>One product line of an order. Part of the Order aggregate.</summary>
internal sealed class OrderLine
{
    public OrderLine(string sku, int quantity, decimal unitPrice)
    {
        Sku = sku;
        Quantity = quantity;
        UnitPrice = unitPrice;
    }

    public string Sku { get; private set; }

    public int Quantity { get; private set; }

    public decimal UnitPrice { get; private set; }

    public decimal LineTotal => Quantity * UnitPrice;
}

/// <summary>What a caller asks for when placing an order.</summary>
internal sealed record NewOrderLine(string Sku, int Quantity, decimal UnitPrice);
