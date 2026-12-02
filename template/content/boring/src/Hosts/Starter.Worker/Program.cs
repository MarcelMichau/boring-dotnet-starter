using Starter.Messaging;
using Starter.Modularity;
using Starter.Modularity.Features;
//#if (sampleModule)
using Starter.Orders;
//#endif
//#if (workflows)
using Starter.Worker.Workflows;
//#endif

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

builder.AddWorkflows();           // Durable Task Scheduler worker (Workflows/)
//#endif

// TODO(phase 6): `job <name>` mode, which runs one job (scheduled jobs, dlq-replay, smoke-test, audit-retention,
// audit-erase) and exits.

builder.Build().Run();
