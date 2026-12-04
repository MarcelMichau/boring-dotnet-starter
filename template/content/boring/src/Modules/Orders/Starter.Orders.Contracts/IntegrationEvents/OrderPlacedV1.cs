using System.Text.Json;
using System.Text.Json.Serialization;
using Starter.SharedKernel;

namespace Starter.Orders.Contracts.IntegrationEvents;

/// <summary>An order was placed. Additive optional fields change in place; breaking changes get a V2 (design-messaging.md).</summary>
public sealed record OrderPlacedV1(Guid OrderId, string CustomerReference, decimal Total, DateTimeOffset PlacedAt) : IIntegrationEvent
{
    public static string Subject => "orders.order-placed.v1";

    public string OrderingKey => OrderId.ToString();
}

/// <summary>Source-generated JSON for the Orders integration events (publishers and consumers use the same metadata).</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(OrderPlacedV1))]
public sealed partial class OrdersIntegrationEventsJsonContext : JsonSerializerContext;
