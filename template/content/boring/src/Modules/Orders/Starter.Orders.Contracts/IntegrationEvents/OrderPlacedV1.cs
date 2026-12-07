using System.Text.Json;
using System.Text.Json.Serialization;
using Starter.SharedKernel;

namespace Starter.Orders.Contracts.IntegrationEvents;

public sealed record OrderPlacedV1(Guid OrderId, string CustomerReference, decimal Total, DateTimeOffset PlacedAt) : IIntegrationEvent
{
    public static string Subject => "orders.order-placed.v1";

    public string OrderingKey => OrderId.ToString();
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(OrderPlacedV1))]
public sealed partial class OrdersIntegrationEventsJsonContext : JsonSerializerContext;
