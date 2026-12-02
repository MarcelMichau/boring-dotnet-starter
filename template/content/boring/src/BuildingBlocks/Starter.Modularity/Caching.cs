using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using StackExchange.Redis;

namespace Starter.Modularity;

/// <summary>
/// HybridCache for handlers that want it (design-api-pipeline.md: explicit, no output caching). With a <c>cache</c>
/// connection (the AppHost wires Redis locally and Azure Managed Redis in Azure) Redis is its L2, through Aspire's
/// client with Entra authentication; without one (integration tests) it runs in memory only.
/// </summary>
public static class Caching
{
    /// <summary>The connection name the AppHost wires (<c>ConnectionStrings__cache</c>).</summary>
    public const string ConnectionName = "cache";

    public static IHostApplicationBuilder AddApplicationCache(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddHybridCache();
        if (string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString(ConnectionName)))
        {
            return builder;
        }

        // Aspire's own health check reports Unhealthy; a cache outage only degrades the app (design-api-pipeline.md, "Health").
        builder.AddRedisClientBuilder(ConnectionName, settings => settings.DisableHealthChecks = true)
            .WithAzureAuthentication()
            .WithDistributedCache();
        builder.Services.AddHealthChecks().AddCheck<RedisHealthCheck>(ConnectionName, HealthStatus.Degraded);
        return builder;
    }

    private sealed class RedisHealthCheck(IConnectionMultiplexer redis) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            try
            {
                await redis.GetDatabase().PingAsync();
                return HealthCheckResult.Healthy();
            }
            catch (RedisException exception)
            {
                return new HealthCheckResult(context.Registration.FailureStatus, exception: exception);
            }
        }
    }
}
