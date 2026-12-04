using Aspire.Hosting.Azure;
using Aspire.Hosting.Dotnet;
using Aspire.Hosting.Azure.AppContainers;
using Azure.Provisioning;
using Azure.Provisioning.AppConfiguration;
using Azure.Provisioning.AppContainers;
using Azure.Provisioning.Expressions;
using Azure.Provisioning.KeyVault;
using Azure.Provisioning.ServiceBus;
using Microsoft.Extensions.Hosting;
using Starter.Modularity.Persistence;
using Starter.Modules;
using Starter.Platform.Jobs;

namespace Starter.AppHost.Infrastructure;

/// <summary>What the application's processes connect to.</summary>
internal sealed record AppDependencies(
    IResourceBuilder<AzureSqlDatabaseResource> Database,
    IResourceBuilder<AzureServiceBusResource> ServiceBus,
    ConfigurationStores Configuration,
    Telemetry Telemetry,
    EntraRegistrations? Entra)
{
    //#if (workflows)
    /// <summary>The Durable Task Scheduler the Worker hosts orchestrations on.</summary>
    public WorkflowsBackend? Workflows { get; init; }

    //#endif
}

internal static class Compute
{
    /// <summary>
    /// The Container Apps environment: workload profiles (Consumption), VNet-integrated in dev and prod. Prod's is
    /// internal (no public endpoint) with a private DNS zone for its default domain; dev's is external (difference #1).
    /// Both are fixed at creation. No Aspire dashboard in Azure: telemetry goes to Application Insights.
    /// </summary>
    public static IResourceBuilder<AzureContainerAppEnvironmentResource>? AddContainerAppsEnvironment(
        this IDistributedApplicationBuilder builder, EnvironmentProfile profile, Network? network, Telemetry telemetry)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(telemetry);
        if (network is null)
        {
            return null;
        }

        var environment = builder.AddAzureContainerAppEnvironment("aca-env")
            .WithDelegatedSubnet(network.ContainerApps)
            .WithDashboard(false)
            .ConfigureInfrastructure(infra =>
                infra.GetProvisionableResources().OfType<ContainerAppManagedEnvironment>().Single().IsZoneRedundant = profile.ZoneRedundant);

        if (telemetry.Logs is not null)
        {
            environment.WithAzureLogAnalyticsWorkspace(telemetry.Logs);
        }

        if (profile.InternalEnvironment)
        {
            environment.WithInternalLoadBalancer(network.VirtualNetwork);
        }

        return environment;
    }

    /// <summary>
    /// The application's processes: the migration service, the API and the Worker. In Azure each gets its own
    /// user-assigned managed identity and explicit least-privilege role assignments (design-environments.md, "Identity
    /// &amp; access"); Aspire's defaults would grant Data Owner on App Configuration and Service Bus (S02).
    /// </summary>
    public static void AddCompute(this IDistributedApplicationBuilder builder, EnvironmentProfile profile, AppDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(dependencies);
        var (database, serviceBus, configuration, telemetry, entra) = dependencies;

        // Shared settings (design-configuration.md): the same values for every app and job, as environment variables, so a
        // settings-only change gives every app a new revision and a rollback restores the revision's own values.
        var sharedSettings = SharedSettings.For(builder.Configuration, profile.AppEnvironment);

        var migrations = builder.AddDotnetProject("migrations", "../Starter.MigrationService/Starter.MigrationService.csproj")
            .WithEnvironment("DOTNET_ENVIRONMENT", profile.AppEnvironment)
            .WithSharedSettings(sharedSettings)
            .WithReference(database)
            .WaitFor(database);

        var api = builder.AddDotnetProject(Identity.ApiName, "../Starter.Api/Starter.Api.csproj")
            .WithEnvironment("ASPNETCORE_ENVIRONMENT", profile.AppEnvironment)
            .WithSharedSettings(sharedSettings)
            .WithEnvironment("ASPNETCORE_FORWARDEDHEADERS_ENABLED", "true")   // TLS ends at the Container Apps ingress
            .WithExternalHttpEndpoints()   // dev: public behind IP rules; prod: reachable from the VNet only (internal environment)
            .WithHttpProbe(ProbeType.Liveness, "/health/live")
            .WithHttpProbe(ProbeType.Readiness, "/health/ready")   // also the local health check
            .WaitForCompletion(migrations);   // local run; in Azure the run-migrations pipeline step orders it (S05)

        var worker = builder.AddDotnetProject("worker", "../Starter.Worker/Starter.Worker.csproj")
            .WithEnvironment("DOTNET_ENVIRONMENT", profile.AppEnvironment)
            .WithSharedSettings(sharedSettings)
            .WithReference(serviceBus)
            .WaitFor(serviceBus)
            .WaitForCompletion(migrations);

        // The smoke test (design-environments.md): the Worker image in `job smoke-test` mode, checking the API from
        // inside the environment. Locally it starts from the dashboard; in Azure it is a scheduled job that the deploy
        // workflow also starts after each deploy (S16: one scheduled job serves both).
        var jobs = PlatformJobs.Compose(ModuleCatalog.All).Values.Select(job => job.Description);
        var smokeTest = builder.AddDotnetProject(PlatformJobs.Smoke.Name, "../Starter.Worker/Starter.Worker.csproj")
            .WithArgs("job", PlatformJobs.Smoke.Name)
            .WithEnvironment("DOTNET_ENVIRONMENT", profile.AppEnvironment)
            .WithSharedSettings(sharedSettings);

        if (!profile.IsAzure)
        {
            api.WithReference(database);
            worker.WithReference(database);
            //#if (workflows)
            if (dependencies.Workflows is { } localWorkflows)
            {
                worker.WithWorkflows(localWorkflows, identity: null);
            }

            //#endif
            smokeTest.WithReference(api).WaitFor(api).WithExplicitStart();
            builder.AddJobs(jobs, profile, dependencies, migrations, sharedSettings);
            return;
        }

        var apiIdentity = builder.AddAzureUserAssignedIdentity("api-identity");
        var workerIdentity = builder.AddAzureUserAssignedIdentity("worker-identity");
        var migrationsIdentity = builder.AddAzureUserAssignedIdentity("migrations-identity");

        // The migration job reads neither flags nor runtime settings, so it gets no App Configuration access at all.
        migrations.WithAzureUserAssignedIdentity(migrationsIdentity)
            .WithTelemetryPublisher(telemetry, migrationsIdentity)
            .PublishAsMigrationJob();

        api.WithAzureUserAssignedIdentity(apiIdentity)
            .WithTelemetryPublisher(telemetry, apiIdentity)
            .WithRuntimeDatabase(database)
            .WithReadOnlyConfiguration(configuration)
            .WithScale(profile.ApiMinReplicas, profile.ApiMaxReplicas);

        worker.WithAzureUserAssignedIdentity(workerIdentity)
            .WithTelemetryPublisher(telemetry, workerIdentity)
            .WithRuntimeDatabase(database)
            .WithReadOnlyConfiguration(configuration)
            .WithRoleAssignments(serviceBus, ServiceBusBuiltInRole.AzureServiceBusDataSender, ServiceBusBuiltInRole.AzureServiceBusDataReceiver)
            // The Worker's audit actor is its managed identity (design-audit.md, "Actors").
            .WithEnvironment("Messaging__ActorId", workerIdentity.Resource.PrincipalId)
            .WithScale(profile.WorkerMinReplicas, profile.WorkerMaxReplicas)
            .WithServiceBusScaleRules(serviceBus, workerIdentity, profile.MessagesPerReplica);
        //#if (workflows)
        if (dependencies.Workflows is { } workflows)
        {
            worker.WithWorkflows(workflows, workerIdentity);
        }
        //#endif

        // The API's app name, not its environment FQDN: dev's ingress IP allow list blocks FQDN calls even from inside
        // the environment, and app-name calls skip it (S16). The schedule runs in UTC.
        var smokeTestIdentity = builder.AddAzureUserAssignedIdentity($"{PlatformJobs.Smoke.Name}-identity");
        smokeTest.WithAzureUserAssignedIdentity(smokeTestIdentity)
            .WithTelemetryPublisher(telemetry, smokeTestIdentity)
            .WithEnvironment("Smoke__ApiBaseAddress", $"http://{api.Resource.Name}")
            .PublishAsScheduledAzureContainerAppJob(PlatformJobs.Smoke.Schedule!, (_, job) =>
            {
                job.Configuration.ReplicaTimeout = 600;   // two checks with up to 3 minutes each for a cold dev API
                job.Configuration.ReplicaRetryLimit = 0;   // a failure is a result, not something to retry
            });


        // The app and job identities' database users, each in its role (design-audit.md, "Who may write").
        var principals = new List<DatabasePrincipal>
        {
            new(apiIdentity, AppRuntimeRole.Name),
            new(workerIdentity, AppRuntimeRole.Name),
        };
        principals.AddRange(builder.AddJobs(jobs, profile, dependencies, migrations, sharedSettings));
        for (var i = 0; i < principals.Count; i++)
        {
            migrations.WithEnvironment($"Database__AppPrincipals__{i}__Name", principals[i].Identity.Resource.PrincipalName)
                .WithEnvironment($"Database__AppPrincipals__{i}__ClientId", principals[i].Identity.Resource.ClientId)
                .WithEnvironment($"Database__AppPrincipals__{i}__Role", principals[i].Role);
        }

        if (entra is not null)
        {
            var registration = entra.Entra;
            api.WithEnvironment("AzureAd__Instance", "https://login.microsoftonline.com/")
                .WithEnvironment("AzureAd__TenantId", registration.GetOutput("tenantId"))
                .WithEnvironment("AzureAd__ClientId", registration.GetOutput("apiClientId"))
                .WithEnvironment("AzureAd__Audience", registration.GetOutput("audience"))
                .WithEnvironment("Api__Docs__OAuth__ClientId", registration.GetOutput("docsClientId"))
                .WithEnvironment("Api__Docs__OAuth__ScopePrefix", registration.GetOutput("identifierUri"));
        }

        if (!profile.InternalEnvironment)
        {
            api.WithIngressAllowList(builder.AddParameterFromConfiguration("dev-allowed-ips", "Parameters:dev_allowed_ips"));
        }

        builder.AddRunMigrationsStep(migrations.Resource, [api.Resource, worker.Resource]);
    }

    /// <summary>Sets each shared setting as an environment variable (<c>Orders:Limit</c> → <c>Orders__Limit</c>).</summary>
    internal static IResourceBuilder<T> WithSharedSettings<T>(this IResourceBuilder<T> app, IReadOnlyList<KeyValuePair<string, string>> settings)
        where T : IResourceWithEnvironment
    {
        foreach (var (key, value) in settings)
        {
            app.WithEnvironment(SharedSettings.EnvironmentVariableName(key), value);
        }

        return app;
    }

    // Aspire infers its default SQL db_owner grant from compute resource references, including environment values.
    // Bind the connection string only in the Container Apps template, after that inference. The migration job gets
    // the default grant, and creates the runtime users before either app's provisioning step.
    private static IResourceBuilder<DotnetProjectResource> WithRuntimeDatabase(
        this IResourceBuilder<DotnetProjectResource> app, IResourceBuilder<AzureSqlDatabaseResource> database) =>
        app.PublishAsAzureContainerApp((infra, containerApp) =>
        {
            containerApp.Template.Containers.Single().Value!.Env.Add(new ContainerAppEnvironmentVariable
            {
                Name = $"ConnectionStrings__{database.Resource.Name}",
                Value = database.Resource.ConnectionStringExpression.AsProvisioningParameter(infra, "appDatabase"),
            });
        });

    /// <summary>
    /// App Configuration Data Reader (flags and runtime settings) and Key Vault Secrets
    /// User; nothing else on either store.
    /// </summary>
    private static IResourceBuilder<T> WithReadOnlyConfiguration<T>(this IResourceBuilder<T> app, ConfigurationStores stores)
        where T : IResourceWithEnvironment
    {
        if (stores.AppConfiguration is { } appConfiguration)
        {
            app.WithReference(appConfiguration)
                .WithRoleAssignments(appConfiguration, AppConfigurationBuiltInRole.AppConfigurationDataReader);
        }

        if (stores.KeyVault is { } keyVault)
        {
            app.WithReference(keyVault)
                .WithRoleAssignments(keyVault, KeyVaultBuiltInRole.KeyVaultSecretsUser);
        }

        return app;
    }

    private static IResourceBuilder<DotnetProjectResource> WithScale(this IResourceBuilder<DotnetProjectResource> app, int minReplicas, int maxReplicas) =>
        app.PublishAsAzureContainerApp((_, containerApp) =>
        {
            containerApp.Template.Scale.MinReplicas = minReplicas;
            containerApp.Template.Scale.MaxReplicas = maxReplicas;
        });

    /// <summary>
    /// KEDA scales the Worker on its subscriptions' backlogs (design-messaging.md, S10): one <c>azure-servicebus</c> rule per
    /// subscription in <see cref="ModuleCatalog.Messaging"/>, read with the Worker's own identity (it holds Data Receiver), so
    /// there is no connection string. Gap filled: Aspire has no scale-rule API, so the rules go through
    /// <c>PublishAsAzureContainerApp</c>.
    /// </summary>
    private static IResourceBuilder<DotnetProjectResource> WithServiceBusScaleRules(
        this IResourceBuilder<DotnetProjectResource> worker,
        IResourceBuilder<AzureServiceBusResource> serviceBus,
        IResourceBuilder<AzureUserAssignedIdentityResource> identity,
        int messagesPerReplica) =>
        worker.PublishAsAzureContainerApp((infra, containerApp) =>
        {
            var namespaceName = serviceBus.Resource.NameOutputReference.AsProvisioningParameter(infra);
            var identityId = identity.Resource.Id.AsProvisioningParameter(infra);
            foreach (var subscription in ModuleCatalog.Messaging.Modules.SelectMany(module => module.Subscriptions))
            {
                containerApp.Template.Scale.Rules.Add(new ContainerAppScaleRule
                {
                    Name = $"sb-{subscription.Topic}-{subscription.Name}",
                    Custom = new ContainerAppCustomScaleRule
                    {
                        CustomScaleRuleType = "azure-servicebus",
                        Metadata =
                        {
                            ["namespace"] = namespaceName,
                            ["topicName"] = subscription.Topic,
                            ["subscriptionName"] = subscription.Name,
                            ["messageCount"] = messagesPerReplica.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        },
                        Identity = identityId,
                    },
                });
            }
        });

    /// <summary>
    /// Dev's API ingress accepts only the listed addresses: one allow rule per comma-separated entry in
    /// <c>Parameters__dev_allowed_ips</c> (e.g. <c>203.0.113.7/32,198.51.100.0/24</c>). Aspire has no ingress IP API, so the
    /// rules are added with <c>PublishAsAzureContainerApp</c> (S02).
    /// Gap filled: Azure.Provisioning has no Bicep lambda or loop expression, so the list is built with Bicep's
    /// <c>map()</c> written as a raw expression. An empty value yields one rule with an empty range, which Azure
    /// rejects: the deploy fails instead of leaving the API open to everyone.
    /// </summary>
    private static void WithIngressAllowList(this IResourceBuilder<DotnetProjectResource> app, IResourceBuilder<ParameterResource> allowedIps) =>
        app.PublishAsAzureContainerApp((infra, containerApp) =>
        {
            var ips = allowedIps.AsProvisioningParameter(infra).BicepIdentifier;
            var entries = $"split({ips}, ',')";
            var rules = new IdentifierExpression(
                $"map(range(0, length({entries})), i => {{ name: 'allow-${{i}}', ipAddressRange: trim({entries}[i]), action: 'Allow' }})");
            containerApp.Configuration.Ingress.IPSecurityRestrictions =
                BicepList<ContainerAppIPSecurityRestrictionRule>.FromExpression(_ => new ContainerAppIPSecurityRestrictionRule(), rules);
        });
}
