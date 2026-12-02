//#if (workflows)
using Starter.Worker.Workflows;

//#endif
var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();

// Modules: one explicit line per module (`dotnet new boring-module` prints it), e.g.
// builder.AddOrdersWorker();
//#if (workflows)

builder.AddWorkflows();           // Durable Task Scheduler worker (Workflows/)
//#endif

// TODO(phase 2/6): outbox relay and Service Bus processors (long-running mode), and `job <name>` mode,
// which runs one job (scheduled jobs, dlq-replay, smoke-test, audit-retention, audit-erase) and exits.

builder.Build().Run();
