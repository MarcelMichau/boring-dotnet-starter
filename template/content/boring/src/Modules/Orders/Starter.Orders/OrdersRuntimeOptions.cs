using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace Starter.Orders;

internal sealed class OrdersRuntimeOptions
{
    public const string SectionName = "Runtime:Orders";

    [Range(typeof(decimal), "0", "1000000")]
    public decimal FreeDeliveryThreshold { get; set; } = 500m;
}

[OptionsValidator]
internal sealed partial class OrdersRuntimeOptionsValidator : IValidateOptions<OrdersRuntimeOptions>;
