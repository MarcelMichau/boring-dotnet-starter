using Aspire.Hosting.Azure;
using Azure.Provisioning.Roles;
using Azure.Provisioning.Sql;

namespace Starter.AppHost.Infrastructure;

internal static class Data
{
    private const string DatabaseName = "app-db";

    public static IResourceBuilder<AzureSqlDatabaseResource> AddData(this IDistributedApplicationBuilder builder, EnvironmentProfile profile, Network? network)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var sql = builder.AddAzureSqlServer("sql")
            .RunAsContainer(container => container.WithAzureSqlDatabaseImage().WithDataVolume());

        var database = sql.AddDatabase(DatabaseName).WithDefaultAzureSku();

        if (network is not null)
        {
            network.PrivateEndpoints.AddPrivateEndpoint(sql);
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

    public static void WithAdministrator(
        this IResourceBuilder<AzureSqlDatabaseResource> database, IResourceBuilder<AzureUserAssignedIdentityResource> identity)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(identity);

        database.ApplicationBuilder.CreateResourceBuilder(database.Resource.Parent)
            .ClearDefaultRoleAssignments()
            .ConfigureInfrastructure(infra =>
            {
                var server = infra.GetProvisionableResources().OfType<SqlServer>().Single();
                infra.Remove(infra.GetProvisionableResources().OfType<UserAssignedIdentity>().Single());

                server.Administrators.Login = identity.Resource.PrincipalName.AsProvisioningParameter(infra);
                server.Administrators.Sid = identity.Resource.PrincipalId.AsProvisioningParameter(infra);
            });
    }
}
