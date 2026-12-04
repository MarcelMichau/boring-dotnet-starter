using Acme.Shop.MigrationService;
using Acme.Shop.Modularity.Persistence;
using Acme.Shop.Modules;
using Acme.Shop.Platform.Persistence;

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
