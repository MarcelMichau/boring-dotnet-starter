using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Starter.Modularity.Idempotency;
using Starter.Modularity.Persistence;

namespace Starter.MigrationService;

/// <summary>
/// In Azure, first writes the shared-settings snapshot (design-configuration.md). Then applies every registered schema's
/// migrations in registration order (platform first, then each module), joins the app and job identities to their
/// database roles (app_runtime, audit_retention, audit_erase; design-audit.md), and stops the host so the process exits: exit code 0 on success; an exception
/// fails the run and, in Azure, the job execution.
/// </summary>
internal sealed partial class MigrationRunner(
    IEnumerable<IDatabaseMigration> migrations,
    IServiceProvider services,
    IOptions<DatabaseOptions> database,
    IHostApplicationLifetime lifetime,
    IHostEnvironment environment,
    ILogger<MigrationRunner> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var activitySource = new ActivitySource(environment.ApplicationName);
        using var activity = activitySource.StartActivity("Apply migrations");

        try
        {
            // Azure: the shared-settings snapshot the new revisions load, before anything else changes.
            if (services.GetService<SharedSettingsSnapshot>() is { } sharedSettings)
            {
                await sharedSettings.EnsureAsync(stoppingToken);
            }

            foreach (var migration in migrations)
            {
                var applied = await migration.ApplyAsync(services, stoppingToken);
                LogApplied(logger, migration.Name, applied.Count, applied);
            }

            if (database.Value.AppPrincipals.Count > 0)
            {
                await using var scope = services.CreateAsyncScope();
                await using var connection = new SqlConnection(scope.ServiceProvider.GetRequiredService<PlatformDbContext>().Database.GetConnectionString());
                await connection.OpenAsync(stoppingToken);
                await AppRuntimeRole.EnsureMembersAsync(connection, database.Value.AppPrincipals, stoppingToken);
                foreach (var (role, members) in database.Value.AppPrincipals.CountBy(principal => principal.Role))
                {
                    LogRoleMembers(logger, role, members);
                }
            }
        }
        catch (Exception exception)
        {
            activity?.AddException(exception);
            LogFailed(logger, exception);
            Environment.ExitCode = 1;
            throw;
        }
        finally
        {
            lifetime.StopApplication();
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Context}: applied {Count} migration(s) {Migrations}")]
    private static partial void LogApplied(ILogger logger, string context, int count, IReadOnlyList<string> migrations);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Role}: {Count} identit(ies) are members.")]
    private static partial void LogRoleMembers(ILogger logger, string role, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "The migration job failed; the rollout must not continue.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
