using Azure.Provisioning.AppContainers;
using Azure.Provisioning.RedisEnterprise;
using Azure.Provisioning.ServiceBus;
using Azure.Provisioning.Sql;

// S11: zone redundancy from the AppHost for the prod shape: the Container Apps environment (workload profiles, VNet),
// Azure SQL General Purpose provisioned, Service Bus Premium, Azure Managed Redis with HA, and a Dedicated DTS.
var builder = DistributedApplication.CreateBuilder(args);

var vnet = builder.AddAzureVirtualNetwork("vnet", "10.11.0.0/16");
var aca = vnet.AddSubnet("aca", "10.11.0.0/23");

builder.AddAzureContainerAppEnvironment("s11-env")
    .WithDelegatedSubnet(aca)
    .WithDashboard(false)
    .ConfigureInfrastructure(infra =>
        infra.GetProvisionableResources().OfType<ContainerAppManagedEnvironment>().Single().IsZoneRedundant = true);

builder.AddContainer("hello", "mcr.microsoft.com/k8se/quickstart", "latest")
    .WithHttpEndpoint(targetPort: 80)
    .PublishAsAzureContainerApp((_, app) => { app.Template.Scale.MinReplicas = 3; app.Template.Scale.MaxReplicas = 3; });

builder.AddAzureSqlServer("sql")
    .ConfigureInfrastructure(infra =>
    {
        var db = infra.GetProvisionableResources().OfType<SqlDatabase>().Single();
        db.Sku = new SqlSku { Name = "GP_Gen5", Tier = "GeneralPurpose", Family = "Gen5", Capacity = 2 };
        db.IsZoneRedundant = true;
    })
    .AddDatabase("app-db").WithDefaultAzureSku();

builder.AddAzureServiceBus("messaging")
    .ConfigureInfrastructure(infra =>
    {
        var ns = infra.GetProvisionableResources().OfType<ServiceBusNamespace>().Single();
        ns.Sku = new ServiceBusSku { Name = ServiceBusSkuName.Premium, Tier = ServiceBusSkuTier.Premium, Capacity = 1 };
    });

builder.AddAzureManagedRedis("cache")
    .ConfigureInfrastructure(infra =>
        infra.GetProvisionableResources().OfType<RedisEnterpriseCluster>().Single().HighAvailability = RedisEnterpriseHighAvailability.Enabled);

builder.AddBicepTemplate("dts", "Bicep/dts.bicep");

builder.Build().Run();
