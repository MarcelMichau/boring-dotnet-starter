using System.Text.Json;
using System.Text.Json.Serialization;
using Starter.Modularity;
using Starter.Orders.Domain;
using Starter.Orders.Features.CancelOrder;
using Starter.Orders.Features.PlaceOrder;

namespace Starter.Orders.Features;

internal sealed record OrderResponse(
    Guid Id,
    string CustomerReference,
    string DeliveryAddress,
    string Status,
    decimal Total,
    DateTimeOffset PlacedAt,
    DateTimeOffset? ConfirmedAt,
    DateTimeOffset? CancelledAt,
    string? CancellationReason,
    bool IsExpress,
    bool FreeDelivery,
    IReadOnlyList<OrderLineResponse> Lines)
{
    public static OrderResponse From(Order order) => new(
        order.Id.Value,
        order.CustomerReference,
        order.DeliveryAddress,
        order.Status.ToString(),
        order.Total,
        order.PlacedAt,
        order.ConfirmedAt,
        order.CancelledAt,
        order.CancellationReason,
        order.IsExpress,
        order.FreeDelivery,
        [.. order.Lines.Select(line => new OrderLineResponse(line.Sku, line.Quantity, line.UnitPrice))]);
}

internal sealed record OrderLineResponse(string Sku, int Quantity, decimal UnitPrice);

internal sealed record VersionedOrder(OrderResponse Order, string ETag)
{
    public static VersionedOrder From(Order order) => new(OrderResponse.From(order), order.ETag());
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
[JsonSerializable(typeof(OrderResponse))]
[JsonSerializable(typeof(PlaceOrderRequest))]
[JsonSerializable(typeof(CancelOrderRequest))]
internal sealed partial class OrdersJsonContext : JsonSerializerContext;
