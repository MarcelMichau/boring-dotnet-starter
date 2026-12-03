using Aspire.Hosting.Azure;
using Azure.Provisioning.Sql;
using Azure.Provisioning.Storage;

namespace Starter.AppHost.Infrastructure;

internal static class Data
{
    /// <summary>The connection name every module DbContext reads (<c>ModuleDatabase.ConnectionName</c>).</summary>
    public const string DatabaseName = "app-db";

    /// <summary>
    /// One database, one schema per module (design-solution-layout.md). Azure SQL in dev and prod: Entra-only
    /// authentication (Aspire's default for Azure SQL), a private endpoint, and Aspire's admin deployment script running
    /// inside the VNet. Locally the same resource runs as a SQL Server container with a data volume.
    /// </summary>
    public static IResourceBuilder<AzureSqlDatabaseResource> AddData(this IDistributedApplicationBuilder builder, EnvironmentProfile profile, Network? network)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var sql = builder.AddAzureSqlServer("sql")
            .RunAsContainer(container => container.WithDataVolume());

        // WithDefaultAzureSku drops Aspire's free-offer settings, which the SKUs below don't allow (S01).
        var database = sql.AddDatabase(DatabaseName).WithDefaultAzureSku();

        if (network is not null)
        {
            sql.WithAdminDeploymentScriptSubnet(network.DeploymentScripts);
            network.PrivateEndpoints.AddPrivateEndpoint(sql);

            // Aspire's storage account for the admin deployment script: no anonymous blob access (Azure.Storage.BlobPublicAccess).
            // Shared-key access stays on because the script's container instance mounts its file share with the key.
            // AddAzureSqlServer creates it as "<server>-store"; Aspire keeps the property that holds it internal.
            var scriptStorage = builder.Resources.OfType<AzureStorageResource>().SingleOrDefault(resource => resource.Name == $"{sql.Resource.Name}-store")
                ?? throw new InvalidOperationException("Aspire didn't create the SQL deployment script storage account where expected.");
            builder.CreateResourceBuilder(scriptStorage)
                .ConfigureInfrastructure(infra =>
                    infra.GetProvisionableResources().OfType<StorageAccount>().Single().AllowBlobPublicAccess = false);
        }

        sql.ConfigureInfrastructure(infra =>
        {
            var server = infra.GetProvisionableResources().OfType<SqlServer>().Single();
            server.PublicNetworkAccess = ServerNetworkAccessFlag.Disabled;
            server.MinTlsVersion = SqlMinimalTlsVersion.Tls1_2;

            var db = infra.GetProvisionableResources().OfType<SqlDatabase>().Single();
            if (profile.SqlServerless)
            {
                // General Purpose serverless: pauses after an hour idle, so dev costs storage only overnight.
                db.Sku = new SqlSku { Name = "GP_S_Gen5", Tier = "GeneralPurpose", Family = "Gen5", Capacity = 2 };
                db.AutoPauseDelay = 60;
                db.MinCapacity = 0.5;
            }
            else
            {
                db.Sku = new SqlSku { Name = "GP_Gen5", Tier = "GeneralPurpose", Family = "Gen5", Capacity = profile.SqlVCores };
            }

            db.IsZoneRedundant = profile.ZoneRedundant;
        });

        return database;
    }
}
