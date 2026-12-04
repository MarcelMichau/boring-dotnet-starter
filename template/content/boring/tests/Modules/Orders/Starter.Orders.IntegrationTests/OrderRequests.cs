using System.Net.Http.Json;
using Starter.Modularity.Idempotency;

namespace Starter.Orders.IntegrationTests;

/// <summary>Request helpers shared by the endpoint tests.</summary>
internal static class OrderRequests
{
    public static object NewOrder(int lines = 1) => new
    {
        customerReference = "CUST-42",
        deliveryAddress = "1 Long Street, Cape Town",
        lines = Enumerable.Range(1, lines).Select(i => new { sku = $"SKU-{i}", quantity = 2, unitPrice = 10.25m }).ToArray(),
    };

    public static async Task<HttpResponseMessage> PlaceAsync(this HttpClient client, object? body = null, string? idempotencyKey = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/orders") { Content = JsonContent.Create(body ?? NewOrder()) };
        request.Headers.Add(IdempotencyEndpoints.HeaderName, idempotencyKey ?? Guid.NewGuid().ToString());
        return await client.SendAsync(request, ct);
    }

    public static async Task<HttpResponseMessage> CancelAsync(this HttpClient client, Guid id, string? ifMatch, string reason = "changed my mind", CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/v1/orders/{id}/cancel") { Content = JsonContent.Create(new { reason }) };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return await client.SendAsync(request, ct);
    }
}

/// <summary>The order JSON the API returns (tests read it with System.Text.Json web defaults).</summary>
internal sealed record OrderDto(
    Guid Id, string CustomerReference, string DeliveryAddress, string Status, decimal Total, DateTimeOffset PlacedAt, DateTimeOffset? CancelledAt,
    string? CancellationReason, bool FreeDelivery);
