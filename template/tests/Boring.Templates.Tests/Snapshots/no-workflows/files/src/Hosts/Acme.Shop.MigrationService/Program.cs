using Acme.Shop.MigrationService;
using Acme.Shop.Modularity.Persistence;
using Acme.Shop.Modules;
using Acme.Shop.Platform.Persistence;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder.AddPlatformMigrations();
builder.Services.AddHostedService<MigrationRunner>();

foreach (var module in ModuleCatalog.All)
{
    module.AddMigrations(builder);
}

builder.Build().Run();
