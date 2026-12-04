using Acme.Shop.Messaging;
using Acme.Shop.Modules;
using Acme.Shop.Worker.Jobs;
using Acme.Shop.Worker.Workflows;
using Acme.Shop.Platform;
using Acme.Shop.Platform.Features;

// `job <name>`: run one job and exit with its result (Container Apps Jobs start the Worker image this way).
if (args is ["job", var job, ..])
{
    return await WorkerJobs.RunAsync(job, args[2..]);
}

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder.AddFeatureFlags();        // Microsoft.FeatureManagement; App Configuration + refresh loop in Azure
builder.AddApplicationCache();    // HybridCache, in memory
builder.AddServiceBusMessaging(); // Service Bus client + one processor per module subscription (the modules add their relays)

// Modules: every module in ModuleCatalog.All (src/Modules/Acme.Shop.Modules), the one explicit list.
foreach (var module in ModuleCatalog.All)
{
    module.AddWorker(builder);
}

// Durable Task Scheduler worker and client (Workflows/), with every module's orchestrations.
builder.AddWorkflows(workflows =>
{
    foreach (var module in ModuleCatalog.All)
    {
        module.AddWorkflows(workflows);
    }
});

await builder.Build().RunAsync();
return 0;
