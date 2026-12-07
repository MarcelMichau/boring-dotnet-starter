using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FeatureManagement;

namespace Starter.Modularity.Features;

[AttributeUsage(AttributeTargets.Field)]
public sealed class FeatureFlagAttribute : Attribute
{
    public string Owner { get; init; } = "";

    public string RemoveBy { get; init; } = "";
}

public sealed record RequiredFeatureMetadata(string Feature);

public static class FeatureFlags
{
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
                : TypedResults.NotFound();
        });
        return builder;
    }
}

