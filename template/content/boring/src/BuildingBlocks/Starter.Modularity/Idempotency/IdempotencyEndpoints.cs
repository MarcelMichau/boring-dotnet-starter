using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Starter.SharedKernel;

namespace Starter.Modularity.Idempotency;

/// <summary>Marks an endpoint that requires <c>Idempotency-Key</c>. Read by the architecture tests and OpenAPI.</summary>
public sealed record RequiresIdempotencyKey;

/// <summary>
/// <c>Idempotency-Key</c> on create-style POST endpoints (design-api-pipeline.md): a retried request replays the stored
/// response instead of creating a second resource. The records live in an <see cref="IIdempotencyStore"/>, which the
/// API host registers (Starter.Platform: the <c>platform</c> schema, kept 24 hours).
/// </summary>
public static class IdempotencyEndpoints
{
    public const string HeaderName = "Idempotency-Key";
    public const string ReplayedHeaderName = "Idempotency-Replayed";
    public const int MaxKeyLength = 100;

    private static readonly string[] s_replayedHeaders = ["Location", "ETag", "Content-Type"];

    public static TBuilder RequireIdempotencyKey<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder
    {
        builder.WithMetadata(new RequiresIdempotencyKey());
        builder.AddEndpointFilter(InvokeAsync);
        foreach (var status in new[] { StatusCodes.Status409Conflict, StatusCodes.Status422UnprocessableEntity })
        {
            builder.WithMetadata(new ProducesResponseTypeMetadata(status, typeof(Microsoft.AspNetCore.Mvc.ProblemDetails), ["application/problem+json"]));
        }

        return builder;
    }

    private static async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var key = http.Request.Headers[HeaderName].ToString();
        if (string.IsNullOrWhiteSpace(key) || key.Length > MaxKeyLength)
        {
            return Problem(StatusCodes.Status400BadRequest, "Idempotency key required",
                $"Send a unique {HeaderName} header (at most {MaxKeyLength} characters, e.g. a UUID) with this request.", "idempotency.key-required");
        }

        var services = http.RequestServices;
        var caller = services.GetRequiredService<ICurrentActor>().Actor.Id;
        var hash = RequestHash(context, services.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions);
        var store = services.GetRequiredService<IIdempotencyStore>();
        var ct = http.RequestAborted;

        var claim = await store.BeginAsync(caller, key, hash, ct);
        if (!claim.Claimed)
        {
            if (claim.RequestHash != hash)
            {
                return Problem(StatusCodes.Status422UnprocessableEntity, "Idempotency key reused",
                    $"This {HeaderName} was already used for a different request. Use a new key for a new request.", "idempotency.key-reused");
            }

            if (claim.Response is { } stored)
            {
                await ReplayAsync(http, stored);
                return Results.Empty;
            }

            http.Response.Headers.RetryAfter = "1";
            return Problem(StatusCodes.Status409Conflict, "Request in progress",
                $"A request with this {HeaderName} is still being processed. Retry shortly.", "idempotency.in-progress");
        }

        object? result;
        try
        {
            result = await next(context);
        }
        catch
        {
            await store.AbandonAsync();
            throw;
        }

        if (result is not IResult httpResult)
        {
            throw new InvalidOperationException($"Idempotent endpoints return an IResult; {http.GetEndpoint()?.DisplayName} returned {result?.GetType().Name ?? "null"}.");
        }

        // Run the result into a buffer, so the exact response (status, headers, body) can be stored and replayed.
        var original = http.Response.Body;
        await using var buffer = new MemoryStream();
        http.Response.Body = buffer;
        try
        {
            await httpResult.ExecuteAsync(http);
        }
        finally
        {
            http.Response.Body = original;
        }

        if (http.Response.StatusCode >= 500)
        {
            await store.AbandonAsync(); // the client can retry with the same key
        }
        else
        {
            await store.CompleteAsync(new IdempotentResponse(
                http.Response.StatusCode,
                s_replayedHeaders.Where(name => http.Response.Headers.ContainsKey(name))
                    .ToDictionary(name => name, name => http.Response.Headers[name].ToString()),
                buffer.ToArray()));
        }

        buffer.Position = 0;
        await buffer.CopyToAsync(original, ct);
        return Results.Empty;
    }

    private static async Task ReplayAsync(HttpContext http, IdempotentResponse response)
    {
        http.Response.StatusCode = response.Status;
        foreach (var (name, value) in response.Headers)
        {
            http.Response.Headers[name] = value;
        }

        http.Response.Headers[ReplayedHeaderName] = "true";
        if (response.Body is { Length: > 0 } body)
        {
            await http.Response.Body.WriteAsync(body, http.RequestAborted);
        }
    }

    /// <summary>Method, path and the bound request body (re-serialised, so formatting differences don't matter).</summary>
    private static string RequestHash(EndpointFilterInvocationContext context, JsonSerializerOptions json)
    {
        var http = context.HttpContext;
        var bodyType = http.GetEndpoint()?.Metadata.GetMetadata<IAcceptsMetadata>()?.RequestType;
        var body = bodyType is null ? null : context.Arguments.FirstOrDefault(argument => argument?.GetType() == bodyType);
        // The same metadata the endpoint bound the body with: the module's source-generated JSON context.
        var text = $"{http.Request.Method} {http.Request.Path}\n{(body is null ? "" : JsonSerializer.Serialize(body, json.GetTypeInfo(bodyType!)))}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    private static ProblemHttpResult Problem(int status, string title, string detail, string code) =>
        ProblemMappings.Problem(status, title, detail, code);
}

/// <summary>
/// Where idempotency records live: one per caller and key. Scoped: one instance per request, which remembers the key it
/// claimed for <see cref="CompleteAsync"/> and <see cref="AbandonAsync"/>.
/// </summary>
public interface IIdempotencyStore
{
    /// <summary>
    /// Claims the key for this request (<see cref="IdempotencyClaim.Claimed"/>), or reports the record another request
    /// holds: its request hash, and its response once completed.
    /// </summary>
    Task<IdempotencyClaim> BeginAsync(string callerId, string key, string requestHash, CancellationToken cancellationToken);

    /// <summary>Stores the response for the claimed key, so retries replay it.</summary>
    Task CompleteAsync(IdempotentResponse response);

    /// <summary>Releases the claimed key (the request failed), so the client can retry with it.</summary>
    Task AbandonAsync();
}

/// <summary>The outcome of <see cref="IIdempotencyStore.BeginAsync"/>.</summary>
public sealed record IdempotencyClaim(bool Claimed, string RequestHash, IdempotentResponse? Response);

/// <summary>A stored response: status, the replayed headers (Location, ETag, Content-Type) and the body.</summary>
public sealed record IdempotentResponse(int Status, IReadOnlyDictionary<string, string> Headers, byte[] Body);
