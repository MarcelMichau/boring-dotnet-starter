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

    /// <summary>Every job and the registration of what it needs: the platform's, then each module's.</summary>
    private static Dictionary<string, Action<IHostApplicationBuilder>> Registrations()
    {
        var jobs = new Dictionary<string, Action<IHostApplicationBuilder>>(StringComparer.Ordinal)
        {
            [SmokeTest.Name] = builder => builder.AddSmokeTest(),
            [PlatformJobs.Housekeeping.Name] = builder => builder.AddHousekeeping(),
            [PlatformJobs.AuditRetention.Name] = builder => builder.AddAuditRetention(),
            [PlatformJobs.AuditErase.Name] = builder => builder.AddAuditErase(),
            [PlatformJobs.DeadLetterReplay.Name] = builder => builder.AddDeadLetterReplay(),
        };
        foreach (var module in ModuleCatalog.All)
        {
            foreach (var job in module.Jobs)
            {
                jobs[job.Name] = builder =>
                {
                    builder.Services.AddCurrentActor();
                    builder.Services.AddOutboxMessaging(ModuleCatalog.Messaging);
                    module.AddJob(builder, job.Name);
                };
            }
        }

        return jobs;
    }

    public static async Task<int> RunAsync(string name, string[] args)
    {
        var jobs = Registrations();
        if (!jobs.TryGetValue(name, out var register))
        {
            await Console.Error.WriteLineAsync($"Unknown job '{name}'. Jobs: {string.Join(", ", jobs.Keys.Order(StringComparer.Ordinal))}.");
            return UnknownJob;
        }

        var builder = Host.CreateApplicationBuilder(args);
        builder.Configuration.AddCommandLine(args, JobArguments.SwitchMappings);
        builder.AddServiceDefaults();
        register(builder);

        using var host = builder.Build();
        await host.StartAsync();   // telemetry exporters and options validation
        try
        {
            await using var scope = host.Services.CreateAsyncScope();
            scope.ServiceProvider.GetService<IActorContext>()?.Use(new Actor(name, ActorType.System));
            var job = scope.ServiceProvider.GetRequiredKeyedService<IJob>(name);
            return await job.RunAsync(host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping);
        }
        finally
        {
            await host.StopAsync();   // flushes telemetry before the container exits
        }
    }
}

/// <summary>The jobs' command-line switches, mapped onto their settings sections.</summary>
internal static class JobArguments
{
    public static IDictionary<string, string> SwitchMappings { get; } =
        DeadLetterReplayOptions.SwitchMappings.Concat(AuditEraseOptions.SwitchMappings).ToDictionary(StringComparer.Ordinal);
}
