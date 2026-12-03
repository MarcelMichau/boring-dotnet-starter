using System.Net.Http.Json;
using Starter.Modularity.Idempotency;

namespace Starter.ModuleName.IntegrationTests;

/// <summary>Request helpers shared by the endpoint tests.</summary>
internal static class ItemRequests
{
    public static async Task<HttpResponseMessage> CreateItemAsync(this HttpClient client, string name, CancellationToken ct, string? idempotencyKey = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/modulename/items") { Content = JsonContent.Create(new { name }) };
        request.Headers.Add(IdempotencyEndpoints.HeaderName, idempotencyKey ?? Guid.NewGuid().ToString());
        return await client.SendAsync(request, ct);
    }
}

/// <summary>The item JSON the API returns (tests read it with System.Text.Json web defaults).</summary>
internal sealed record ItemDto(Guid Id, string Name, DateTimeOffset CreatedAt);
