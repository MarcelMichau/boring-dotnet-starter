namespace Starter.Worker.Jobs;

/// <summary>A job the Worker runs in <c>job &lt;name&gt;</c> mode; its result is the process exit code.</summary>
internal interface IWorkerJob
{
    Task<int> RunAsync(CancellationToken cancellationToken);
}

/// <summary>
/// <c>job &lt;name&gt;</c> mode (design-solution-layout.md): the Worker image runs one job and exits with its result, so a
/// Container Apps Job execution succeeds or fails with it. The job host has the service defaults (telemetry, shared
/// settings, resilience, service discovery) and only what the job needs, not the Worker's processors and relays.
/// Phase 6 adds the scheduled jobs, dlq-replay, audit-retention and audit-erase.
/// </summary>
internal static class WorkerJobs
{
    /// <summary>Exit code for a name no job has.</summary>
    public const int UnknownJob = 2;

    public static async Task<int> RunAsync(string name, string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        builder.AddServiceDefaults();
        builder.AddSmokeTest();

        using var host = builder.Build();
        var job = host.Services.GetKeyedService<IWorkerJob>(name);
        if (job is null)
        {
            await Console.Error.WriteLineAsync($"Unknown job '{name}'. Jobs: {SmokeTest.Name}.");
            return UnknownJob;
        }

        await host.StartAsync();   // telemetry exporters and options validation
        try
        {
            return await job.RunAsync(host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping);
        }
        finally
        {
            await host.StopAsync();   // flushes telemetry before the container exits
        }
    }
}
