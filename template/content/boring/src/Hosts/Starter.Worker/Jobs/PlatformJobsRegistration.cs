using System.ComponentModel.DataAnnotations;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using Starter.Messaging;
using Starter.Modularity;
using Starter.Modularity.Idempotency;
using Starter.Modularity.Jobs;
using Starter.Modularity.Persistence;
using Starter.Platform.Idempotency;
using Starter.Platform.Jobs;
using Starter.Platform.Persistence;

namespace Starter.Worker.Jobs;

/// <summary>The platform's jobs (<see cref="PlatformJobs"/>) and what each needs.</summary>
internal static class PlatformJobsRegistration
{
    public static IHostApplicationBuilder AddHousekeeping(this IHostApplicationBuilder builder)
    {
        builder.AddJobDatabase();
        builder.Services.AddJob<HousekeepingJob>(PlatformJobs.Housekeeping.Name);
        return builder;
    }

    public static IHostApplicationBuilder AddAuditRetention(this IHostApplicationBuilder builder)
    {
        builder.AddJobDatabase();
        builder.Services.AddOptions<AuditOptions>().BindConfiguration(AuditOptions.SectionName).ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<AuditOptions>, AuditOptionsValidator>();
        builder.Services.AddJob<AuditRetentionJob>(PlatformJobs.AuditRetention.Name);
        return builder;
    }

    public static IHostApplicationBuilder AddAuditErase(this IHostApplicationBuilder builder)
    {
        builder.AddJobDatabase();
        builder.Services.AddOptions<AuditEraseOptions>().BindConfiguration(AuditEraseOptions.SectionName).ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<AuditEraseOptions>, AuditEraseOptionsValidator>();
        builder.Services.AddJob<AuditEraseJob>(PlatformJobs.AuditErase.Name);
        return builder;
    }

    public static IHostApplicationBuilder AddDeadLetterReplay(this IHostApplicationBuilder builder)
    {
        builder.AddAzureServiceBusClient("messaging");
        builder.Services.AddOptions<DeadLetterReplayOptions>().BindConfiguration(DeadLetterReplayOptions.SectionName).ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<DeadLetterReplayOptions>, DeadLetterReplayOptionsValidator>();
        builder.Services.AddSingleton<DeadLetterReplay>();
        builder.Services.AddJob<DeadLetterReplayJob>(PlatformJobs.DeadLetterReplay.Name);
        return builder;
    }

    /// <summary>
    /// An open connection to the application database as the job's own identity (its database role decides what it may
    /// do). The connection string is the one the AppHost binds for every app: managed identity in Azure.
    /// </summary>
    private static void AddJobDatabase(this IHostApplicationBuilder builder)
    {
        builder.Services.AddCurrentActor();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddScoped(_ => new SqlConnection(builder.Configuration.GetConnectionString(ModuleDatabase.ConnectionName)
            ?? throw new InvalidOperationException($"ConnectionStrings:{ModuleDatabase.ConnectionName} is not set.")));
    }
}

/// <summary>Daily: sent outbox rows older than 7 days and expired idempotency keys, in batches.</summary>
internal sealed partial class HousekeepingJob(SqlConnection connection, TimeProvider clock, ILogger<HousekeepingJob> logger) : IJob
{
    private const int BatchSize = 1000;

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        await connection.OpenAsync(cancellationToken);
        var now = clock.GetUtcNow();
        foreach (var (schema, count) in await OutboxCleanup.DeleteSentAsync(connection, now, BatchSize, cancellationToken))
        {
            LogOutbox(logger, count, schema);
        }

        var expired = await IdempotencyCleanup.DeleteExpiredAsync(connection, now, BatchSize, cancellationToken);
        LogIdempotency(logger, expired);
        return 0;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Deleted {Count} sent outbox row(s) from {Schema}.")]
    private static partial void LogOutbox(ILogger logger, long count, string schema);

    [LoggerMessage(Level = LogLevel.Information, Message = "Deleted {Count} expired idempotency record(s).")]
    private static partial void LogIdempotency(ILogger logger, long count);
}

/// <summary>The audit retention period, a Worker host setting per environment (design-audit.md, "Retention").</summary>
internal sealed class AuditOptions
{
    public const string SectionName = "Audit";

    /// <summary>Prod 2557 (7 years), dev 90 (appsettings.{Environment}.json); locally the default.</summary>
    [Range(1, 36_500)]
    public int RetentionDays { get; set; } = 90;
}

[OptionsValidator]
internal sealed partial class AuditOptionsValidator : IValidateOptions<AuditOptions>;

/// <summary>Daily: audit entries older than <c>Audit:RetentionDays</c>, in small batches, per module.</summary>
internal sealed partial class AuditRetentionJob(SqlConnection connection, IOptions<AuditOptions> options, TimeProvider clock, ILogger<AuditRetentionJob> logger) : IJob
{
    private const int BatchSize = 500;

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        await connection.OpenAsync(cancellationToken);
        var cutoff = clock.GetUtcNow().AddDays(-options.Value.RetentionDays);
        foreach (var (schema, count) in await AuditMaintenance.DeleteExpiredAsync(connection, cutoff, BatchSize, cancellationToken))
        {
            LogDeleted(logger, count, schema, options.Value.RetentionDays);
        }

        return 0;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Deleted {Count} audit entr(ies) older than {Days} days from {Schema}.")]
    private static partial void LogDeleted(ILogger logger, long count, string schema, int days);
}

/// <summary><c>job audit-erase --actor &lt;oid&gt;</c>: whose actor columns to pseudonymise.</summary>
internal sealed class AuditEraseOptions
{
    public const string SectionName = "AuditErase";

    public static IDictionary<string, string> SwitchMappings { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["--actor"] = $"{SectionName}:{nameof(ActorId)}",
    };

    /// <summary>The Entra object ID (<c>oid</c>) to erase from every audit table.</summary>
    [Required]
    public string? ActorId { get; set; }
}

[OptionsValidator]
internal sealed partial class AuditEraseOptionsValidator : IValidateOptions<AuditEraseOptions>;

/// <summary>
/// By hand, for an erasure request (runbooks.md, "Erasure request"): replaces the actor's ID in every audit table's
/// actor columns with a fixed tombstone. What changed stays; who did it is gone. The log names no actor ID.
/// </summary>
internal sealed partial class AuditEraseJob(SqlConnection connection, IOptions<AuditEraseOptions> options, ILogger<AuditEraseJob> logger) : IJob
{
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        await connection.OpenAsync(cancellationToken);
        foreach (var (schema, count) in await AuditMaintenance.EraseActorAsync(connection, options.Value.ActorId!, cancellationToken))
        {
            LogErased(logger, count, schema);
        }

        return 0;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Pseudonymised {Count} actor value(s) in {Schema}.")]
    private static partial void LogErased(ILogger logger, long count, string schema);
}

/// <summary>By hand: replays a subscription's dead letters (<see cref="DeadLetterReplay"/>).</summary>
internal sealed class DeadLetterReplayJob(DeadLetterReplay replay) : IJob
{
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        await replay.RunAsync(cancellationToken);
        return 0;
    }
}
