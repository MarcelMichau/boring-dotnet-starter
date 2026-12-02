using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Starter.Modularity;

/// <summary>
/// Cross-cutting API setup, so Starter.Api stays a thin composition root (design-api-pipeline.md).
/// </summary>
public static class ApiPlatform
{
    /// <summary>The route prefix every module endpoint lives under.</summary>
    public const string ApiRoutePrefix = "/v1";

    public static TBuilder AddApiPlatform<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        // Unexpected exceptions and bare status codes become ProblemDetails (with traceId).
        builder.Services.AddProblemDetails();

        // TODO(phase 2): authentication (Microsoft.Identity.Web; dotnet user-jwts locally), authorization with the
        // authenticated-caller fallback policy, Asp.Versioning + OpenAPI 3.2 + Scalar (S09), validation, JSON options,
        // idempotency store, rate limiting and request timeouts.
        return builder;
    }

    /// <summary>
    /// The versioned route group every module maps its endpoints into (<c>api.MapOrders()</c>).
    /// </summary>
    public static RouteGroupBuilder MapApi(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // TODO(phase 2): /v{version:apiVersion} with Asp.Versioning, RequireAuthorization() and the rate limiter.
        return endpoints.MapGroup(ApiRoutePrefix);
    }
}
