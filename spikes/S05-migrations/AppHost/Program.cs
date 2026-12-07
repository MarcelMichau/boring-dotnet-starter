using Aspire.Hosting.Pipelines;
using Azure;
using Azure.Identity;
using Azure.ResourceManager;
using Azure.ResourceManager.AppContainers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Azure.Provisioning.AppContainers;
using Azure.Provisioning.Sql;

var builder = DistributedApplication.CreateBuilder(args);
var environment = builder.Environment.EnvironmentName;
builder.AddAzureContainerAppEnvironment($"s05-{environment}").WithDashboard(false);

var schemaVersion = builder.Configuration["SpikeSchemaVersion"] ?? "1";
var failMigration = builder.Configuration["SpikeFailMigration"] ?? "false";

var db = builder.AddAzureSqlServer($"s05-{environment}-sql")
    .AddDatabase("app-db")
    .WithDefaultAzureSku();
builder.CreateResourceBuilder(db.Resource.Parent).ConfigureInfrastructure(infra =>
{
    var database = infra.GetProvisionableResources().OfType<SqlDatabase>().Single();
    database.Sku = new SqlSku { Name = "Basic", Tier = "Basic", Capacity = 5 };
    database.MaxSizeBytes = 2_147_483_648;
});

var migrations = builder.AddDotnetProject($"s05-{environment}-migrations", "../Migrations/S05.Migrations.csproj")
    .WithReference(db)
    .WithEnvironment("TargetVersion", schemaVersion)
    .WithEnvironment("FailMigration", failMigration)
    .PublishAsAzureContainerAppJob((_, job) =>
    {
        job.Configuration.TriggerType = ContainerAppJobTriggerType.Manual;
        job.Configuration.ReplicaTimeout = 600;
        job.Configuration.ReplicaRetryLimit = 0;
    });

var api = builder.AddDotnetProject($"s05-{environment}-api", "../Api/S05.Api.csproj")
    .WithReference(db)
    .WithHttpEndpoint(targetPort: 8080)
    .WithExternalHttpEndpoints()
    .WithEnvironment("ExpectedVersion", schemaVersion)
    .WaitForCompletion(migrations);

builder.Pipeline.AddStep("run-migrations", async context =>
{
    var config = context.Services.GetRequiredService<IConfiguration>();
    var subscription = config["Azure:SubscriptionId"] ?? throw new InvalidOperationException("Azure:SubscriptionId is not set.");
    var group = config["Azure:ResourceGroup"] ?? throw new InvalidOperationException("Azure:ResourceGroup is not set.");
    var arm = new ArmClient(new AzureCliCredential(), subscription);
    var job = arm.GetContainerAppJobResource(ContainerAppJobResource.CreateResourceIdentifier(subscription, group, migrations.Resource.Name));

    var started = await job.StartAsync(WaitUntil.Completed, cancellationToken: context.CancellationToken);
    var name = started.Value.Name;
    context.Logger.LogInformation("S05-STEP started job execution {Execution} at {Time:O}", name, DateTimeOffset.UtcNow);

    while (true)
    {
        await Task.Delay(TimeSpan.FromSeconds(10), context.CancellationToken);
        var execution = (await job.GetContainerAppJobExecutionAsync(name, context.CancellationToken)).Value.Data;
        var status = execution.Status?.ToString();
        if (status == "Succeeded")
        {
            context.Logger.LogInformation("S05-STEP job execution {Execution} succeeded at {Time:O}", name, DateTimeOffset.UtcNow);
            return;
        }
        if (status is "Failed" or "Stopped" or "Degraded")
        {
            throw new InvalidOperationException($"Migration job execution {name} ended with status {status}; the rollout stops here.");
        }
    }
},
dependsOn: new[] { $"provision-{migrations.Resource.Name}-containerapp" },
requiredBy: new[] { $"provision-{api.Resource.Name}-containerapp" });

builder.Build().Run();
