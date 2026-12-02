namespace Starter.Orders.Domain;

/// <summary>Strongly typed order ID. Time-ordered (Guid version 7).</summary>
internal readonly record struct OrderId(Guid Value)
{
    public static OrderId New() => new(Guid.CreateVersion7());

    public override string ToString() => Value.ToString();
}
