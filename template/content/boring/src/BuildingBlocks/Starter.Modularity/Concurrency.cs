using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.EntityFrameworkCore;
using Starter.SharedKernel;

namespace Starter.Modularity;

/// <summary>Strong ETags from SQL rowversions: <c>"&lt;base64&gt;"</c> (design-api-pipeline.md).</summary>
public static class ETags
{
    public static string From(byte[] rowVersion) => $"\"{Convert.ToBase64String(rowVersion)}\"";

    public static string ETag(this AggregateRoot aggregate)
    {
        ArgumentNullException.ThrowIfNull(aggregate);
        return From(aggregate.RowVersion);
    }

    /// <summary>Adds the <c>ETag</c> header to a result.</summary>
    public static IResult WithETag(this IResult result, string etag) => new ETagResult(result, etag);

    private sealed class ETagResult(IResult inner, string etag) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.Headers.ETag = etag;
            return inner.ExecuteAsync(httpContext);
        }
    }
}

/// <summary>
/// The client's <c>If-Match</c> header. Bind it as <c>IfMatch? ifMatch</c>; <c>.RequireIfMatch()</c> guarantees it is
/// present (428 otherwise), so endpoints may use <c>ifMatch!</c>.
/// </summary>
public sealed record IfMatch(string Value)
{
    public const string HeaderName = "If-Match";

    /// <summary>The rowversion the client last saw; null when the value isn't one of our ETags (it then can't match).</summary>
    public byte[]? RowVersion
    {
        get
        {
            var value = Value.Trim();
            if (value.Length < 2 || value[0] != '"' || value[^1] != '"')
            {
                return null;
            }

            var buffer = new byte[value.Length];
            return Convert.TryFromBase64String(value[1..^1], buffer, out var written) ? buffer[..written] : null;
        }
    }

    public static ValueTask<IfMatch?> BindAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var header = context.Request.Headers.IfMatch.ToString();
        return ValueTask.FromResult(string.IsNullOrWhiteSpace(header) ? null : new IfMatch(header));
    }

    /// <summary>True when the client's ETag is the aggregate's current version.</summary>
    public bool Matches(AggregateRoot aggregate)
    {
        ArgumentNullException.ThrowIfNull(aggregate);
        return RowVersion is { } version && version.AsSpan().SequenceEqual(aggregate.RowVersion);
    }
}

/// <summary>Marks an endpoint that requires <c>If-Match</c>. Read by the architecture tests and OpenAPI.</summary>
public sealed record RequiresIfMatch;

public static class ConcurrencyEndpoints
{
    /// <summary>Every state change to an existing resource requires <c>If-Match</c>: missing → 428.</summary>
    public static TBuilder RequireIfMatch<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder
    {
        builder.WithMetadata(new RequiresIfMatch());
        builder.AddEndpointFilter(async (context, next) =>
            string.IsNullOrWhiteSpace(context.HttpContext.Request.Headers.IfMatch)
                ? TypedResults.Problem(
                    statusCode: StatusCodes.Status428PreconditionRequired,
                    title: "Precondition required",
                    detail: "Send the resource's current ETag in the If-Match header.",
                    extensions: new Dictionary<string, object?> { ["code"] = "concurrency.if-match-required" })
                : await next(context));
        builder.WithMetadata(new ProducesResponseTypeMetadata(StatusCodes.Status428PreconditionRequired, typeof(Microsoft.AspNetCore.Mvc.ProblemDetails), ["application/problem+json"]));
        builder.WithMetadata(new ProducesResponseTypeMetadata(StatusCodes.Status412PreconditionFailed, typeof(Microsoft.AspNetCore.Mvc.ProblemDetails), ["application/problem+json"]));
        return builder;
    }

    /// <summary>
    /// Sets the version the client last saw as the original concurrency value, so a concurrent change between the
    /// read and the save surfaces as a <see cref="PreconditionFailedError"/>.
    /// </summary>
    public static void UseExpectedVersion(this DbContext db, AggregateRoot aggregate, IfMatch ifMatch)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(ifMatch);
        db.Entry(aggregate).Property(a => a.RowVersion).OriginalValue = ifMatch.RowVersion ?? [];
    }

    /// <summary>Saves; a concurrency conflict becomes a <see cref="PreconditionFailedError"/> (null on success).</summary>
    public static async Task<PreconditionFailedError?> TrySaveChangesAsync(this DbContext db, string resource, string id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            return new PreconditionFailedError(resource, id);
        }
    }
}
