using Acme.Shop.Messaging;
using Acme.Shop.Modularity;
using Acme.Shop.Modularity.Features;
using Acme.Shop.Orders;
using Acme.Shop.Worker.Jobs;
using Acme.Shop.Worker.Workflows;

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
builder.AddOrdersWorker();

// Durable Task Scheduler worker and client (Workflows/), with each module's orchestrations: one line per module.
builder.AddWorkflows(workflows =>
{
    workflows.AddOrdersWorkflows();
});

await builder.Build().RunAsync();
return 0;
