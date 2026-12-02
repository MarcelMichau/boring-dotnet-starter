using System.ComponentModel.DataAnnotations;

namespace Starter.Orders.Features.PlaceOrder;

/// <summary>Shape rules (400) live here as validation attributes; business rules (422) live in the domain.</summary>
internal sealed record PlaceOrderRequest(
    [property: Required, StringLength(100, MinimumLength = 1)] string CustomerReference,
    [property: Required, StringLength(500, MinimumLength = 1)] string DeliveryAddress,
    [property: Required] IReadOnlyList<PlaceOrderLine> Lines);

internal sealed record PlaceOrderLine(
    [property: Required, StringLength(50, MinimumLength = 1)] string Sku,
    [property: Range(1, 10_000)] int Quantity,
    [property: Range(typeof(decimal), "0", "1000000")] decimal UnitPrice);
