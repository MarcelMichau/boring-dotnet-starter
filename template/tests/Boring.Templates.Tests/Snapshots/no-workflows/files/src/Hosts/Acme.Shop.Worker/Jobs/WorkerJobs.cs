using Acme.Shop.Messaging;
using Acme.Shop.Modularity;
using Acme.Shop.Modularity.Jobs;
using Acme.Shop.Modules;
using Acme.Shop.SharedKernel;
using Acme.Shop.Platform.Jobs;

namespace Acme.Shop.Worker.Jobs;

/// <summary>
/// <c>job &lt;name&gt; [options]</c> mode (design-solution-layout.md): the Worker image runs one job and exits with its
/// result, so a Container Apps Job execution succeeds or fails with it. The job host has the service defaults
/// (telemetry, shared settings, resilience, service discovery) and only what the named job needs, not the Worker's
/// processors and relays, so a job validates only its own settings. The job runs as the actor named after it
/// (<c>ActorType.System</c>, design-audit.md).
/// </summary>
internal static class WorkerJobs
{
    /// <summary>Exit code for a name no job has.</summary>
    public const int UnknownJob = 2;

    public static async Task<int> RunAsync(string name, string[] args)
    {
        var jobs = PlatformJobs.Compose(ModuleCatalog.All);
        if (!jobs.TryGetValue(name, out var registration))
        {
            await Console.Error.WriteLineAsync($"Unknown job '{name}'. Jobs: {string.Join(", ", jobs.Keys.Order(StringComparer.Ordinal))}.");
            return UnknownJob;
        }

        var builder = Host.CreateApplicationBuilder(args);
        builder.Configuration.AddCommandLine(args, PlatformJobs.SwitchMappings);
        builder.AddServiceDefaults();
        if (registration.ModuleName is not null)
        {
            builder.Services.AddCurrentActor();
            builder.Services.AddOutboxMessaging(ModuleCatalog.Messaging);
        }

        registration.Description.Register(builder);

        using var host = builder.Build();
        await host.StartAsync();   // telemetry exporters and options validation
        try
        {
            await using var scope = host.Services.CreateAsyncScope();
            scope.ServiceProvider.GetService<IActorContext>()?.Use(new Actor(name, ActorType.System));
            var job = scope.ServiceProvider.GetRequiredService<IJob>();
            return await job.RunAsync(host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping);
        }
        finally
        {
            await host.StopAsync();   // flushes telemetry before the container exits
        }
    }
}
