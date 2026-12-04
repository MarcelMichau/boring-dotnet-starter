using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Starter.Modularity;

/// <summary>
/// HybridCache for handlers that want it (design-api-pipeline.md: explicit, no output caching), in memory per replica.
/// When a module needs a cache shared across replicas, add a Redis L2 (README, "Add a distributed cache"): HybridCache
/// picks up any registered <c>IDistributedCache</c>, so handlers don't change.
/// </summary>
public static class Caching
{
    public static IHostApplicationBuilder AddApplicationCache(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddHybridCache();
        return builder;
    }
}
