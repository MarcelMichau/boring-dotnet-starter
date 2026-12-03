using Starter.AppHost;
using Starter.AppHost.Infrastructure;

var builder = DistributedApplication.CreateBuilder(args);
var profile = EnvironmentProfile.From(builder.Environment, builder.Configuration);

// Local: containers and emulators. dev/prod: Azure, same topology, SKUs from the profile (design-environments.md).
var network = builder.AddNetworking(profile);                                    // VNet in dev and prod; none locally
var telemetry = builder.AddObservability(profile);                               // Application Insights; dashboard locally
var containerApps = builder.AddContainerAppsEnvironment(profile, network, telemetry);
var entra = builder.AddIdentity(profile, containerApps);                         // app registrations; user-jwts locally
var database = builder.AddData(profile, network);
var serviceBus = builder.AddMessaging(profile, network, Modules.Messaging);
var cache = builder.AddCaching(profile, network);
var configuration = builder.AddConfiguration(profile, network);
//#if (workflows)
var workflows = builder.AddWorkflows(profile, network);                         // Durable Task Scheduler; emulator locally
//#endif

builder.AddCompute(profile, new AppDependencies(database, serviceBus, cache, configuration, telemetry, entra)
{
    //#if (workflows)
    Workflows = workflows,
    //#endif
});

// Azure: audit logs, SQL auditing, alerts #1-#10 and the Grafana dashboard (design-observability.md).
if (configuration is { AppConfiguration: { } appConfiguration, KeyVault: { } keyVault })
{
    builder.AddMonitoring(profile, telemetry, new MonitoredResources(
        keyVault, appConfiguration, serviceBus, builder.CreateResourceBuilder(database.Resource.Parent),
        database.Resource.DatabaseName, Identity.ApiName, Compute.SmokeTestName));
}

builder.Build().Run();
