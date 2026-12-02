using System.ComponentModel.DataAnnotations;
using Starter.Modularity;

namespace Starter.Orders.Features.CancelOrder;

/// <summary>The reason is stored in the audit trail: never put personal data in it.</summary>
internal sealed record CancelOrderRequest([property: Required, StringLength(500, MinimumLength = 1)] string Reason);

internal sealed record CancelOrder(Guid OrderId, string Reason, IfMatch IfMatch);
