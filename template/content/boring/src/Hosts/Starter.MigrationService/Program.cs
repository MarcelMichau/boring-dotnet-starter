using Starter.MigrationService;
using Starter.Modularity.Persistence;
//#if (sampleModule)
using Starter.Orders;
//#endif

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder.AddPlatformMigrations();  // the platform schema (idempotency records) first
builder.Services.AddHostedService<MigrationRunner>();

// Modules: one explicit line per module (`dotnet new boring-module` prints it).
//#if (sampleModule)
builder.AddOrdersMigrations();
//#endif

builder.Build().Run();
