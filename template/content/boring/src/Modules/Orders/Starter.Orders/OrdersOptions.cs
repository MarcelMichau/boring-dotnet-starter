using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace Starter.Orders;

/// <summary>Static Orders settings, bound to <c>Orders</c> and validated on start (design-configuration.md).</summary>
internal sealed class OrdersOptions
{
    public const string SectionName = "Orders";

    /// <summary>The most lines one order may have (a business rule: more → 422 <c>orders.too-many-lines</c>).</summary>
    [Range(1, 500)]
    public int MaxLinesPerOrder { get; set; } = 50;
}

[OptionsValidator]
internal sealed partial class OrdersOptionsValidator : IValidateOptions<OrdersOptions>;
