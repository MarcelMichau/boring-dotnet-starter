using Microsoft.Extensions.DependencyInjection;

namespace Starter.Modularity.Jobs;

/// <summary>
/// A job the Worker runs in <c>job &lt;name&gt;</c> mode (design-solution-layout.md, "Jobs"): one Container Apps Job
/// per job, all from the Worker image. Its result is the process exit code, so the execution succeeds or fails with it.
/// The runner sets the actor to the job's name (<c>ActorType.System</c>, design-audit.md) before it starts.
/// </summary>
public interface IJob
{
    Task<int> RunAsync(CancellationToken cancellationToken);
}

/// <summary>What a job needs from the platform, so the AppHost grants exactly that to its identity.</summary>
[Flags]
public enum JobAccess
{
    None = 0,

    /// <summary>Module data through the <c>app_runtime</c> role (audit tables insert-only).</summary>
    Database = 1,

    /// <summary>The audit tables through the <c>audit_retention</c> role: read and delete, nothing else.</summary>
    AuditRetention = 2,

    /// <summary>The audit tables' actor columns through the <c>audit_erase</c> role.</summary>
    AuditErase = 4,

    /// <summary>Service Bus Data Sender and Receiver.</summary>
    ServiceBus = 8,
}

/// <summary>
/// A job's static description, read by the AppHost to declare its Container Apps Job and by the Worker to run it.
/// </summary>
/// <param name="Name">The job's name: its resource, Container Apps Job, <c>job &lt;name&gt;</c> argument and audit actor.</param>
/// <param name="Schedule">A cron expression in UTC; null for a job started by hand (<c>az containerapp job start</c>).</param>
/// <param name="Access">What the job's identity is granted.</param>
public sealed record JobDescription(string Name, string? Schedule, JobAccess Access);

public static class JobRegistration
{
    /// <summary>Registers <typeparamref name="TJob"/> as the job named <paramref name="name"/> (scoped, one per run).</summary>
    public static IServiceCollection AddJob<TJob>(this IServiceCollection services, string name) where TJob : class, IJob
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        services.AddScoped<TJob>();
        services.AddKeyedScoped<IJob>(name, (provider, _) => provider.GetRequiredService<TJob>());
        return services;
    }
}

/// <summary>The platform's own jobs; modules add theirs (e.g. <c>OrdersModule.Jobs</c>).</summary>
public static class PlatformJobs
{
    /// <summary>Daily: sent outbox rows older than 7 days, expired idempotency keys.</summary>
    public static readonly JobDescription Housekeeping = new("housekeeping", "0 2 * * *", JobAccess.Database);

    /// <summary>Daily: audit entries older than <c>Audit:RetentionDays</c> (design-audit.md, "Retention").</summary>
    public static readonly JobDescription AuditRetention = new("audit-retention", "30 2 * * *", JobAccess.AuditRetention);

    /// <summary>By hand: <c>--actor &lt;oid&gt;</c> pseudonymises that actor in every audit table (design-audit.md).</summary>
    public static readonly JobDescription AuditErase = new("audit-erase", null, JobAccess.AuditErase);

    /// <summary>By hand: <c>--subscription &lt;topic&gt;/&lt;subscription&gt;</c> replays dead letters (design-messaging.md).</summary>
    public static readonly JobDescription DeadLetterReplay = new("dlq-replay", null, JobAccess.ServiceBus);

    public static IReadOnlyList<JobDescription> All { get; } = [Housekeeping, AuditRetention, AuditErase, DeadLetterReplay];
}
