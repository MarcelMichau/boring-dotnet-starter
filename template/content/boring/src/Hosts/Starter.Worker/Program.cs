using Starter.Messaging;
using Starter.Modules;
using Starter.Platform;
using Starter.Platform.Features;
using Starter.Worker.Jobs;
//#if (workflows)
using Starter.Worker.Workflows;
//#endif

if (args is ["job", var job, ..])
{
    return await WorkerJobs.RunAsync(job, args[2..]);
}

var builder = Host.CreateApplicationBuilder(args);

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

await builder.Build().RunAsync();
return 0;
