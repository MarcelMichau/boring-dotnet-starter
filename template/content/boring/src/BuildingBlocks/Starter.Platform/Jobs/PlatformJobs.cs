using Starter.Modularity.Jobs;

namespace Starter.Platform.Jobs;

/// <summary>The platform's own jobs; modules add theirs (<c>IModule.Jobs</c>).</summary>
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
