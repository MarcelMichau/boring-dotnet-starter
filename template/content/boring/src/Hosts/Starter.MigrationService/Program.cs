using Starter.MigrationService;
using Starter.Modularity.Persistence;
using Starter.Modules;
using Starter.Platform.Persistence;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder.AddPlatformMigrations();
builder.Services.AddHostedService<MigrationRunner>();

foreach (var module in ModuleCatalog.All)
{
    module.AddMigrations(builder);
}

builder.Build().Run();
