using Starter.Modularity.Persistence;
using Starter.Modules;
using Starter.Platform.Persistence;

namespace Starter.MigrationService;

internal static class MigrationServiceHost
{
    public static HostApplicationBuilder CreateBuilder(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);

        builder.AddServiceDefaults();
        builder.AddPlatformMigrations();
        builder.Services.AddHostedService<MigrationRunner>();

        foreach (var module in ModuleCatalog.All)
        {
            module.AddMigrations(builder);
        }

        return builder;
    }
}
