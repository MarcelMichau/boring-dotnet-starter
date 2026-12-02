using Aspire.Hosting.Azure;
using Azure.Provisioning.RedisEnterprise;

namespace Starter.AppHost.Infrastructure;

internal static class Caching
{
    /// <summary>The connection name HybridCache's Redis L2 reads.</summary>
    public const string CacheName = "cache";

    /// <summary>
    /// HybridCache's L2: Azure Managed Redis behind a private endpoint, Entra auth through access policy assignments
    /// (Aspire's default; no access keys). Smallest SKU without HA in dev, HA in prod. Locally a Redis container.
    /// </summary>
    public static IResourceBuilder<AzureManagedRedisResource> AddCaching(this IDistributedApplicationBuilder builder, EnvironmentProfile profile, Network? network)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var cache = builder.AddAzureManagedRedis(CacheName).RunAsContainer();
        if (network is not null)
        {
            network.PrivateEndpoints.AddPrivateEndpoint(cache);
            cache.ConfigureInfrastructure(infra =>
                // Aspire's default SKU is the smallest Balanced one; HA (replicas across zones) only in prod.
                infra.GetProvisionableResources().OfType<RedisEnterpriseCluster>().Single().HighAvailability =
                    profile.RedisHighAvailability ? RedisEnterpriseHighAvailability.Enabled : RedisEnterpriseHighAvailability.Disabled);
        }

        return cache;
    }
}
