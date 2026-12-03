using Starter.Messaging;
using Starter.Modularity;
using Starter.Modularity.Features;
//#if (sampleModule)
using Starter.Orders;
//#endif
using Starter.Worker.Jobs;
//#if (workflows)
using Starter.Worker.Workflows;
//#endif

// `job <name>`: run one job and exit with its result (Container Apps Jobs start the Worker image this way).
if (args is ["job", var job, ..])
{
    return await WorkerJobs.RunAsync(job, args[2..]);
}

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder.AddFeatureFlags();        // Microsoft.FeatureManagement; App Configuration + refresh loop in Azure
builder.AddApplicationCache();    // HybridCache, Redis L2 when wired
builder.AddServiceBusMessaging(); // Service Bus client + one processor per module subscription (the modules add their relays)

// Modules: one explicit line per module (`dotnet new boring-module` prints it).
//#if (sampleModule)
builder.AddOrdersWorker();
//#endif
//#if (workflows)

// Durable Task Scheduler worker and client (Workflows/), with each module's orchestrations: one line per module.
builder.AddWorkflows(workflows =>
{
    //#if (sampleModule)
    workflows.AddOrdersWorkflows();
    //#endif
});
//#endif

await builder.Build().RunAsync();
return 0;
