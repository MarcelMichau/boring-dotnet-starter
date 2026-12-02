using Aspire.Hosting;
using Aspire.Hosting.Azure;
using Azure.Provisioning.Sql;

var builder = DistributedApplication.CreateBuilder(args);
var environment = builder.Environment.EnvironmentName;
var marker = builder.AddParameter("marker");
builder.AddAzureContainerAppEnvironment($"spike-01-{environment}");

var database = builder.AddAzureSqlServer($"s01-{environment}-sql")
    .ConfigureInfrastructure(infrastructure =>
    {
        var sqlDatabase = infrastructure.GetProvisionableResources().OfType<SqlDatabase>().Single();
        sqlDatabase.Sku = new SqlSku { Name = "Basic", Tier = "Basic", Capacity = 5 };
        sqlDatabase.MaxSizeBytes = 2_147_483_648;
    })
    .AddDatabase("spike-db")
    .WithDefaultAzureSku();

builder.AddDotnetProject($"s01-{environment}-api", "../Api/S01.Api.csproj")
    .WithHttpEndpoint(targetPort: 8080)
    .WithExternalHttpEndpoints()
    .WithReference(database)
    .WithEnvironment("SpikeEnvironment", environment)
    .WithEnvironment("SpikeMarker", marker);

builder.Build().Run();
