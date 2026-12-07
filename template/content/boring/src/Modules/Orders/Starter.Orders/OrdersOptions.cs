using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace Starter.Orders;

internal sealed class OrdersOptions
{
    public const string SectionName = "Orders";

    [Range(1, 500)]
    public int MaxLinesPerOrder { get; set; } = 50;

    [Range(typeof(TimeSpan), "00:05:00", "30.00:00:00")]
    public TimeSpan ExpireUnpaidAfter { get; set; } = TimeSpan.FromDays(1);
}

[OptionsValidator]
internal sealed partial class OrdersOptionsValidator : IValidateOptions<OrdersOptions>;
