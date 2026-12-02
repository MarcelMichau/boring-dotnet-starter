using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Starter.SharedKernel;

namespace Starter.Modularity.Idempotency;

/// <summary>Marks an endpoint that requires <c>Idempotency-Key</c>. Read by the architecture tests and OpenAPI.</summary>
public sealed record RequiresIdempotencyKey;

/// <summary>
/// <c>Idempotency-Key</c> on create-style POST endpoints (design-api-pipeline.md): a retried request replays the stored
/// response instead of creating a second resource.
/// </summary>
public static class IdempotencyEndpoints
{
    public const string HeaderName = "Idempotency-Key";
    public const string ReplayedHeaderName = "Idempotency-Replayed";
    public const int MaxKeyLength = 100;

    private static readonly TimeSpan s_lease = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan s_retention = TimeSpan.FromHours(24);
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
        var db = services.GetRequiredService<PlatformDbContext>();
        var clock = services.GetRequiredService<TimeProvider>();
        var ct = http.RequestAborted;

        var (record, claimed) = await BeginAsync(db, caller, key, hash, clock.GetUtcNow(), ct);
        if (!claimed)
        {
            if (record.RequestHash != hash)
            {
                return Problem(StatusCodes.Status422UnprocessableEntity, "Idempotency key reused",
                    $"This {HeaderName} was already used for a different request. Use a new key for a new request.", "idempotency.key-reused");
            }

            if (record.State == IdempotencyState.Completed)
            {
                await ReplayAsync(http, record);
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
            await AbandonAsync(db, record);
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
            await AbandonAsync(db, record); // the client can retry with the same key
        }
        else
        {
            record.State = IdempotencyState.Completed;
            record.ResponseStatus = http.Response.StatusCode;
            record.ResponseBody = buffer.ToArray();
            record.ResponseHeaders = JsonSerializer.Serialize(s_replayedHeaders
                .Where(name => http.Response.Headers.ContainsKey(name))
                .ToDictionary(name => name, name => http.Response.Headers[name].ToString()));
            await SaveIfStillOursAsync(db);
        }

        buffer.Position = 0;
        await buffer.CopyToAsync(original, ct);
        return Results.Empty;
    }

    /// <summary>Claims the key for this request (claimed = true), or returns the record another request holds.</summary>
    private static async Task<(IdempotencyRecord Record, bool Claimed)> BeginAsync(
        PlatformDbContext db, string caller, string key, string hash, DateTimeOffset now, CancellationToken ct)
    {
        var existing = await db.IdempotencyRecords.FindAsync([caller, key], ct);
        if (existing is null)
        {
            var record = new IdempotencyRecord
            {
                CallerId = caller,
                Key = key,
                RequestHash = hash,
                State = IdempotencyState.InProgress,
                LeaseUntil = now + s_lease,
                ExpiresAt = now + s_retention,
            };
            db.IdempotencyRecords.Add(record);
            try
            {
                await db.SaveChangesAsync(ct);
                return (record, true);
            }
            catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2627 or 2601 })
            {
                db.Entry(record).State = EntityState.Detached; // a concurrent request claimed it first
                return ((await db.IdempotencyRecords.FindAsync([caller, key], ct))!, false);
            }
        }

        var expired = existing.ExpiresAt <= now;
        // A lapsed lease means the earlier attempt died, or outlived the lease (accepted gap, see the design).
        var leaseLapsed = existing.State == IdempotencyState.InProgress && existing.LeaseUntil <= now && existing.RequestHash == hash;
        if (!expired && !leaseLapsed)
        {
            return (existing, false);
        }

        // An expired record is a new request.
        existing.RequestHash = hash;
        existing.State = IdempotencyState.InProgress;
        existing.LeaseUntil = now + s_lease;
        existing.ExpiresAt = expired ? now + s_retention : existing.ExpiresAt;
        existing.ResponseStatus = null;
        existing.ResponseHeaders = null;
        existing.ResponseBody = null;
        try
        {
            await db.SaveChangesAsync(ct);
            return (existing, true);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another retry took the key over first; report its in-progress record.
            await db.Entry(existing).ReloadAsync(ct);
            return (existing, false);
        }
    }

    private static async Task AbandonAsync(PlatformDbContext db, IdempotencyRecord record)
    {
        db.IdempotencyRecords.Remove(record);
        await SaveIfStillOursAsync(db);
    }

    /// <summary>
    /// Saves unless another request took the key over after our lease lapsed; that request owns the record now, and
    /// this response still goes to its client.
    /// </summary>
    private static async Task SaveIfStillOursAsync(PlatformDbContext db)
    {
        try
        {
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (DbUpdateConcurrencyException)
        {
        }
    }

    private static async Task ReplayAsync(HttpContext http, IdempotencyRecord record)
    {
        http.Response.StatusCode = record.ResponseStatus!.Value;
        foreach (var (name, value) in JsonSerializer.Deserialize<Dictionary<string, string>>(record.ResponseHeaders ?? "{}") ?? [])
        {
            http.Response.Headers[name] = value;
        }

        http.Response.Headers[ReplayedHeaderName] = "true";
        if (record.ResponseBody is { Length: > 0 } body)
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
        var text = $"{http.Request.Method} {http.Request.Path}\n{(body is null ? "" : JsonSerializer.Serialize(body, bodyType!, json))}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    private static ProblemHttpResult Problem(int status, string title, string detail, string code) =>
        ProblemMappings.Problem(status, title, detail, code);
}
