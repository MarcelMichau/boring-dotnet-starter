using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.FeatureManagement.AspNetCore;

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
        builder.ProducesProblem(StatusCodes.Status404NotFound);
        builder.WithFeatureGate(feature);
        return builder;
    }
}
