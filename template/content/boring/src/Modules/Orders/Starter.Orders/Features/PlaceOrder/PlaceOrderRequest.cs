using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace Starter.Orders.Features.PlaceOrder;

internal sealed record PlaceOrderRequest(
    [property: Required, StringLength(100, MinimumLength = 1)] string CustomerReference,
    [property: Required, StringLength(500, MinimumLength = 1)] string DeliveryAddress,
    [property: Required] IReadOnlyList<PlaceOrderLine> Lines);

internal sealed record PlaceOrderLine(
    [property: Required, StringLength(50, MinimumLength = 1)] string Sku,
    [property: Range(1, 10_000)] int Quantity,
    [property: Range(typeof(decimal), "0", "1000000"), Description("At most two decimal places.")] decimal UnitPrice) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (decimal.Round(UnitPrice, 2) != UnitPrice)
        {
            yield return new ValidationResult("The field UnitPrice can have at most two decimal places.", [nameof(UnitPrice)]);
        }
    }
}
