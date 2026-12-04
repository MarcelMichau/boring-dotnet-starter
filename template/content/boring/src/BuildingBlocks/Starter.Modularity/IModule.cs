using Microsoft.AspNetCore.Routing;
//#if (workflows)
using Microsoft.DurableTask;
//#endif
using Microsoft.Extensions.Hosting;
using Starter.Messaging;
using Starter.Modularity.Jobs;

namespace Starter.Modularity;

/// <summary>
/// A module's entry point (design-solution-layout.md, "Module registration"): what the AppHost provisions for it and
/// what each host registers. Every module has exactly one, its only public type (rule 6), and is listed once in
/// <c>ModuleCatalog.All</c> (src/Modules/Starter.Modules), the one explicit list every host and the AppHost loop over.
/// A module always has an API surface, an outbox relay and a schema, so those hooks have no default: forgetting one is a
/// compile error. Jobs and workflows are optional.
/// </summary>
public interface IModule
{
    /// <summary>The module's name: its SQL schema, Service Bus topic and own subscription name (e.g. <c>orders</c>).</summary>
    string Name { get; }

    /// <summary>Its topic, published contracts and consuming subscriptions, used by the AppHost and the runtime hosts.</summary>
    MessagingDescription Messaging { get; }

    /// <summary>Its permissions: the API app registration's scopes, and app roles with <c>.All</c> (design-api-pipeline.md).</summary>
    IReadOnlyList<string> Permissions { get; }

    /// <summary>Its jobs: the AppHost declares a Container Apps Job for each, the Worker runs them in <c>job &lt;name&gt;</c> mode.</summary>
    IReadOnlyList<JobDescription> Jobs => [];

    /// <summary>The API's registration: handlers, options, persistence, outbox publishing.</summary>
    void AddApi(IHostApplicationBuilder builder);

    /// <summary>Maps the module's endpoints into the versioned API group (<c>/v{version}</c>).</summary>
    void MapApi(IEndpointRouteBuilder api);

    /// <summary>The Worker's registration: persistence, the outbox relay and any Worker-specific module dependencies.</summary>
    void AddWorker(IHostApplicationBuilder builder);

    /// <summary>The Worker's job host for one of <see cref="Jobs"/>: that job and what it needs.</summary>
    void AddJob(IHostApplicationBuilder builder, string name) =>
        throw new ArgumentOutOfRangeException(nameof(name), name, $"Module '{Name}' has no jobs.");

    /// <summary>The MigrationService's registration: the module schema's migrations.</summary>
    void AddMigrations(IHostApplicationBuilder builder);
    //#if (workflows)

    /// <summary>The Worker's Durable Task registration: the module's orchestrations and activities.</summary>
    void AddWorkflows(DurableTaskRegistry workflows)
    {
    }
    //#endif
}
