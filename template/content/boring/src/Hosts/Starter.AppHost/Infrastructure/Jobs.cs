using Aspire.Hosting.Azure;
using Aspire.Hosting.Dotnet;
using Azure.Provisioning.AppConfiguration;
using Azure.Provisioning.AppContainers;
using Azure.Provisioning.ServiceBus;
using Microsoft.Extensions.Hosting;
using Starter.Modularity.Jobs;
using Starter.Modularity.Persistence;

namespace Starter.AppHost.Infrastructure;

/// <summary>A job identity's database user and the role it joins (created by the migration job).</summary>
internal sealed record DatabasePrincipal(IResourceBuilder<AzureUserAssignedIdentityResource> Identity, string Role);

internal static class Jobs
{
    /// <summary>The longest any job may run before Container Apps stops it (30 minutes).</summary>
    private const int ReplicaTimeoutSeconds = 1800;

    /// <summary>
    /// One Container Apps Job per job (design-solution-layout.md, "Jobs"): the platform's (<see cref="PlatformJobs"/>) and
    /// the modules' (<see cref="Modules.Jobs"/>), all from the Worker project in <c>job &lt;name&gt;</c> mode. Cron jobs
    /// run on their schedule in UTC; the others start by hand (<c>az containerapp job start</c>, runbooks.md). Each job
    /// has its own identity with only what its <see cref="JobAccess"/> asks for. A failed execution isn't retried: it
    /// raises alert #6 instead. Locally each is a resource started from the dashboard.
    /// Returns the database users the migration job must create (Azure only).
    /// </summary>
    public static IReadOnlyList<DatabasePrincipal> AddJobs(
        this IDistributedApplicationBuilder builder, EnvironmentProfile profile, AppDependencies dependencies, IResourceBuilder<DotnetProjectResource> migrations)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(dependencies);
        var principals = new List<DatabasePrincipal>();
        var sharedSettings = SharedSettings.SnapshotNameFor(SharedSettings.Read(profile.AppEnvironment));

        foreach (var description in PlatformJobs.All.Concat(Modules.Jobs))
        {
            var job = builder.AddDotnetProject(description.Name, "../Starter.Worker/Starter.Worker.csproj")
                .WithArgs("job", description.Name)
                .WithEnvironment("DOTNET_ENVIRONMENT", profile.AppEnvironment);
            var usesDatabase = (description.Access & (JobAccess.Database | JobAccess.AuditRetention | JobAccess.AuditErase)) != 0;
            var usesServiceBus = description.Access.HasFlag(JobAccess.ServiceBus);

            if (!profile.IsAzure)
            {
                if (usesDatabase)
                {
                    job.WithReference(dependencies.Database).WaitForCompletion(migrations);
                }

                if (usesServiceBus)
                {
                    job.WithReference(dependencies.ServiceBus).WaitFor(dependencies.ServiceBus);
                }

                job.WithExplicitStart();
                continue;
            }

            var identity = builder.AddAzureUserAssignedIdentity($"{description.Name}-identity");
            job.WithAzureUserAssignedIdentity(identity)
                .WithTelemetryPublisher(dependencies.Telemetry, identity);

            // Shared settings and App Configuration, read-only, like the apps (a module job reads its module's options).
            if (sharedSettings is not null)
            {
                job.WithEnvironment("SharedSettings__Snapshot", sharedSettings);
            }

            if (dependencies.Configuration.AppConfiguration is { } appConfiguration)
            {
                job.WithReference(appConfiguration)
                    .WithRoleAssignments(appConfiguration, AppConfigurationBuiltInRole.AppConfigurationDataReader);
            }

            if (usesServiceBus)
            {
                job.WithReference(dependencies.ServiceBus)
                    .WithRoleAssignments(dependencies.ServiceBus, ServiceBusBuiltInRole.AzureServiceBusDataSender, ServiceBusBuiltInRole.AzureServiceBusDataReceiver);
            }

            if (usesDatabase)
            {
                principals.Add(new DatabasePrincipal(identity, description.Access switch
                {
                    JobAccess.AuditRetention => AppRuntimeRole.AuditRetention,
                    JobAccess.AuditErase => AppRuntimeRole.AuditErase,
                    _ => AppRuntimeRole.Name,
                }));
            }

            var database = usesDatabase ? dependencies.Database : null;
            if (description.Schedule is { } schedule)
            {
                job.PublishAsScheduledAzureContainerAppJob(schedule, (infra, containerAppJob) => Configure(infra, containerAppJob, database));
            }
            else
            {
                job.PublishAsAzureContainerAppJob((infra, containerAppJob) =>
                {
                    containerAppJob.Configuration.TriggerType = ContainerAppJobTriggerType.Manual;
                    Configure(infra, containerAppJob, database);
                });
            }
        }

        return principals;
    }

    /// <summary>
    /// No retries (a failed run raises an alert and the next scheduled run tries again), a 30-minute limit, and the
    /// database connection string bound here, as for the apps (<c>Compute.WithRuntimeDatabase</c>), so Aspire grants
    /// the job no db_owner: its user's role comes from the migration job.
    /// </summary>
    private static void Configure(AzureResourceInfrastructure infra, ContainerAppJob job, IResourceBuilder<AzureSqlDatabaseResource>? database)
    {
        job.Configuration.ReplicaTimeout = ReplicaTimeoutSeconds;
        job.Configuration.ReplicaRetryLimit = 0;
        if (database is not null)
        {
            job.Template.Containers.Single().Value!.Env.Add(new ContainerAppEnvironmentVariable
            {
                Name = $"ConnectionStrings__{database.Resource.Name}",
                Value = database.Resource.ConnectionStringExpression.AsProvisioningParameter(infra, "appDatabase"),
            });
        }
    }
}
