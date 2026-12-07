using Aspire.Hosting.Azure;
using Azure.Provisioning.Sql;
using Azure.Provisioning.Storage;

namespace Starter.AppHost.Infrastructure;

internal static class Data
{
    public const string DatabaseName = "app-db";

    public static IResourceBuilder<AzureSqlDatabaseResource> AddData(this IDistributedApplicationBuilder builder, EnvironmentProfile profile, Network? network)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var sql = builder.AddAzureSqlServer("sql")
            .RunAsContainer(container => container.WithDataVolume());

        var database = sql.AddDatabase(DatabaseName).WithDefaultAzureSku();

        if (network is not null)
        {
            sql.WithAdminDeploymentScriptSubnet(network.DeploymentScripts);
            network.PrivateEndpoints.AddPrivateEndpoint(sql);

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
