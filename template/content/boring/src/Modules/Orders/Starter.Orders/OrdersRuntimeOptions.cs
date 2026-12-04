using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace Starter.Orders;

/// <summary>
/// Orders' runtime settings, bound to <c>Runtime:Orders</c> (design-configuration.md, "Runtime settings"): people change
/// them in App Configuration without a deploy, and an invalid edit keeps the last valid value. Read through
/// <c>IRuntimeOptions&lt;OrdersRuntimeOptions&gt;</c>, once per operation. Listed in docs/runbooks.md.
/// </summary>
internal sealed class OrdersRuntimeOptions
{
    public const string SectionName = "Runtime:Orders";

    /// <summary>An order whose total reaches this amount ships free. Owned by the sales team (runbooks.md).</summary>
    [Range(typeof(decimal), "0", "1000000")]
    public decimal FreeDeliveryThreshold { get; set; } = 500m;
}

[OptionsValidator]
internal sealed partial class OrdersRuntimeOptionsValidator : IValidateOptions<OrdersRuntimeOptions>;
