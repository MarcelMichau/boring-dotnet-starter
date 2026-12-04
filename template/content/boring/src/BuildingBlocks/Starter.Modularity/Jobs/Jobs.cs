using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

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

/// <summary>A Worker job's deployment metadata and its scoped runtime registration.</summary>
public sealed class JobDescription
{
    private readonly Action<IHostApplicationBuilder> _register;

    private JobDescription(string name, string? schedule, JobAccess access, Action<IHostApplicationBuilder> register)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        Schedule = schedule;
        Access = access;
        _register = register;
    }

    public string Name { get; }

    /// <summary>A cron expression in UTC, or null for a manual job.</summary>
    public string? Schedule { get; }

    public JobAccess Access { get; }

    /// <summary>Declares a job and the dependencies needed when the Worker runs it.</summary>
    public static JobDescription For<TJob>(
        string name, string? schedule, JobAccess access, Action<IHostApplicationBuilder> configure,
        Func<IServiceProvider, TJob>? factory = null) where TJob : class, IJob
    {
        ArgumentNullException.ThrowIfNull(configure);
        return new JobDescription(name, schedule, access, builder =>
        {
            configure(builder);
            if (factory is null)
            {
                builder.Services.AddScoped<IJob, TJob>();
            }
            else
            {
                builder.Services.AddScoped<IJob>(provider => factory(provider));
            }
        });
    }

    /// <summary>Registers this job in a host dedicated to its execution.</summary>
    public void Register(IHostApplicationBuilder builder) => _register(builder);
}
