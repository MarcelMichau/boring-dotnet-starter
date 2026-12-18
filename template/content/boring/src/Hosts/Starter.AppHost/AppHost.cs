using Starter.Modules;
using Starter.AppHost;
using Starter.AppHost.Infrastructure;

var builder = DistributedApplication.CreateBuilder(args);
var profile = EnvironmentProfile.From(builder.Environment, builder.Configuration);
AzureNames.Register(builder, profile);

var network = builder.AddNetworking(profile);
var telemetry = builder.AddObservability(profile);
var containerApps = builder.AddContainerAppsEnvironment(profile, network, telemetry);
var entra = builder.AddIdentity(profile, containerApps);
var database = builder.AddData(profile, network);
var serviceBus = builder.AddMessaging(profile, network, ModuleCatalog.Messaging);
var configuration = builder.AddConfiguration(profile, network);
//#if (workflows)
var workflows = builder.AddWorkflows(profile, network);
//#endif

builder.AddCompute(profile, new AppDependencies(database, serviceBus, configuration, telemetry, entra)
{
    //#if (workflows)
    Workflows = workflows,
    //#endif
});

if (configuration is { AppConfiguration: { } appConfiguration, KeyVault: { } keyVault })
{
    builder.AddMonitoring(profile, telemetry, new MonitoredResources(
        keyVault, appConfiguration, serviceBus, builder.CreateResourceBuilder(database.Resource.Parent),
        database.Resource.DatabaseName, Identity.ApiName, Starter.Platform.Jobs.PlatformJobs.Smoke.Name));
}

builder.Build().Run();
