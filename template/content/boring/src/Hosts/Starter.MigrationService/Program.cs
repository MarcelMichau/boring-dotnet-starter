using Starter.MigrationService;
using Starter.Modularity.Persistence;
using Starter.Modules;
using Starter.Platform.Persistence;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder.AddPlatformMigrations();  // the platform schema (idempotency records) first
builder.Services.AddHostedService<MigrationRunner>();

// Modules: every module in ModuleCatalog.All, in its order, after the platform schema.
foreach (var module in ModuleCatalog.All)
{
    module.AddMigrations(builder);
}

builder.Build().Run();
