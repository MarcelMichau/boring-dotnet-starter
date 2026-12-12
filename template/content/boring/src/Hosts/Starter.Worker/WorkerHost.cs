using Starter.Messaging;
using Starter.Modules;
using Starter.Platform;
using Starter.Platform.Features;
//#if (workflows)
using Starter.Worker.Workflows;
//#endif

namespace Starter.Worker;

internal static class WorkerHost
{
    public static HostApplicationBuilder CreateBuilder(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);

        builder.AddExternalSecrets(builder.Environment.IsDevelopment());
        builder.AddServiceDefaults();
        builder.AddFeatureFlags();
        builder.AddApplicationCache();
        builder.AddServiceBusMessaging(ModuleCatalog.Messaging);

        foreach (var module in ModuleCatalog.All)
        {
            module.AddWorker(builder);
        }
        //#if (workflows)

        builder.AddWorkflows(workflows =>
        {
            foreach (var module in ModuleCatalog.All)
            {
                module.AddWorkflows(workflows);
            }
        });
        //#endif

        return builder;
    }
}
