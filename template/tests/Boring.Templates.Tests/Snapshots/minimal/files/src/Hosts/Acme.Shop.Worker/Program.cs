using Acme.Shop.Messaging;
using Acme.Shop.Modules;
using Acme.Shop.Platform;
using Acme.Shop.Platform.Features;
using Acme.Shop.Worker.Jobs;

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

await builder.Build().RunAsync();
return 0;
