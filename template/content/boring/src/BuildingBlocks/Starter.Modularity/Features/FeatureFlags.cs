using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FeatureManagement;

namespace Starter.Modularity.Features;

/// <summary>
/// Lifecycle metadata every feature-flag constant carries (design-configuration.md). An architecture test fails the
/// build when a flag lacks it or when <see cref="RemoveBy"/> has passed. Gap filled: the library has no flag lifecycle.
/// </summary>
[AttributeUsage(AttributeTargets.Field)]
public sealed class FeatureFlagAttribute : Attribute
{
    /// <summary>The team that removes the flag.</summary>
    public string Owner { get; init; } = "";

    /// <summary>ISO date (<c>yyyy-MM-dd</c>) by which the code path and the flag are removed.</summary>
    public string RemoveBy { get; init; } = "";
}

/// <summary>Marks an endpoint gated by a feature flag. Read by OpenAPI and the tests.</summary>
public sealed record RequiredFeatureMetadata(string Feature);

/// <summary>
/// The module side of feature flags (design-configuration.md): the endpoint gate. The hosts register
/// Microsoft.FeatureManagement itself (<c>Starter.Platform.Features.FeatureFlagHosting</c>).
/// </summary>
public static class FeatureFlags
{
    /// <summary>
    /// Gates an endpoint on a flag: 404 when off, like the library's default disabled-feature handler for MVC.
    /// Gap filled: the library documents no minimal API gate. Evaluates through the request's snapshot.
    /// </summary>
    public static TBuilder RequireFeature<TBuilder>(this TBuilder builder, string feature) where TBuilder : IEndpointConventionBuilder
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(feature);

        builder.WithMetadata(new RequiredFeatureMetadata(feature));
        builder.WithMetadata(new ProducesResponseTypeMetadata(StatusCodes.Status404NotFound, typeof(Microsoft.AspNetCore.Mvc.ProblemDetails), ["application/problem+json"]));
        builder.AddEndpointFilter(async (context, next) =>
        {
            var features = context.HttpContext.RequestServices.GetRequiredService<IVariantFeatureManagerSnapshot>();
            return await features.IsEnabledAsync(feature, context.HttpContext.RequestAborted)
                ? await next(context)
                : TypedResults.NotFound();   // bare 404; UseStatusCodePages turns it into ProblemDetails
        });
        return builder;
    }
}

