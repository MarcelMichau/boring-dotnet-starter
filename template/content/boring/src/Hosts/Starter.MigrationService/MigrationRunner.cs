using System.Diagnostics;

namespace Starter.MigrationService;

/// <summary>
/// Applies every registered module's migrations, then stops the host so the process exits
/// (exit code 0 on success; an exception fails the run and, in Azure, the job execution).
/// </summary>
internal sealed partial class MigrationRunner(
    IHostApplicationLifetime lifetime,
    IHostEnvironment environment,
    ILogger<MigrationRunner> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var activitySource = new ActivitySource(environment.ApplicationName);
        using var activity = activitySource.StartActivity("Apply migrations");

        // TODO(phase 2): run each module's DbContext migrations (registered by AddOrdersMigrations() etc.).
        LogNoMigrations(logger);

        lifetime.StopApplication();
        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "No module migrations are registered; nothing to apply.")]
    private static partial void LogNoMigrations(ILogger logger);
}
