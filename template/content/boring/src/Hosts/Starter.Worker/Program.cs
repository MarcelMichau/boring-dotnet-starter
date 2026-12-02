using Starter.Modularity.Features;
//#if (sampleModule)
using Starter.Orders;
//#endif
//#if (workflows)
using Starter.Worker.Workflows;
//#endif

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder.AddFeatureFlags();        // Microsoft.FeatureManagement; contextual targeting from message context

// Modules: one explicit line per module (`dotnet new boring-module` prints it).
//#if (sampleModule)
builder.AddOrdersWorker();
//#endif
//#if (workflows)

builder.AddWorkflows();           // Durable Task Scheduler worker (Workflows/)
//#endif

// TODO(phase 3): outbox relay and Service Bus processors (they feed IntegrationEventDispatcher), with the Service Bus
// topology from each module's messaging description (S07).
// TODO(phase 6): `job <name>` mode, which runs one job (scheduled jobs, dlq-replay, smoke-test, audit-retention,
// audit-erase) and exits.

builder.Build().Run();
