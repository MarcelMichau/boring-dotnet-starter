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

    /// <summary>How long an order may stay unpaid (unconfirmed) before <c>orders-expire-unpaid</c> cancels it.</summary>
    [Range(typeof(TimeSpan), "00:05:00", "30.00:00:00")]
    public TimeSpan ExpireUnpaidAfter { get; set; } = TimeSpan.FromDays(1);
}

[OptionsValidator]
internal sealed partial class OrdersOptionsValidator : IValidateOptions<OrdersOptions>;
