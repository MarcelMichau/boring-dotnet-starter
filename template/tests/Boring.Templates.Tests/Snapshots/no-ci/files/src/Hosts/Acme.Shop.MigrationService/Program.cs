using Acme.Shop.MigrationService;
using Acme.Shop.Modularity.Persistence;
using Acme.Shop.Orders;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults(sharedSettingsFromFiles: true);   // it writes the snapshot the other hosts load
builder.AddSharedSettingsSnapshot();  // Azure: the shared-settings snapshot, written before the migrations
builder.AddPlatformMigrations();  // the platform schema (idempotency records) first
builder.Services.AddHostedService<MigrationRunner>();

// Modules: one explicit line per module (`dotnet new boring-module` prints it).
builder.AddOrdersMigrations();

builder.Build().Run();
