using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Starter.Messaging;
using Starter.Modularity;
using Starter.Modularity.Persistence;
using Starter.ModuleName.Contracts;
using Starter.ModuleName.Features.GetModuleNameAudit;
//-:cnd:noEmit
#if (withExample)
using Starter.ModuleName.Features;
using Starter.ModuleName.Features.CreateModuleNameItem;
using Starter.ModuleName.Features.GetModuleNameItem;
#endif
//+:cnd:noEmit
using Starter.ModuleName.Persistence;

namespace Starter.ModuleName;

/// <summary>
/// The ModuleName module's entry point: the only public type (rule 6), listed once in <c>ModuleCatalog.All</c>
/// (src/Modules/Starter.Modules, rule 10). Every host and the AppHost take the module from there.
/// To add a job, override <see cref="IModule.Jobs"/> and <see cref="IModule.AddJob"/>; to add a Durable Task workflow,
/// override <c>IModule.AddWorkflows</c>. Orders shows both.
/// </summary>
public sealed class ModuleNameModule : IModule
{
    /// <summary>The module's name: its SQL schema, Service Bus topic and subscription name.</summary>
    public string Name => ModuleNameDbContext.Schema;

    /// <summary>
    /// Topic <c>modulename</c>, with no publications or subscriptions yet. To consume an integration event, declare its
    /// typed handler on a subscription here (rule 13). The AppHost derives the filter and the Worker registers the handler.
    /// </summary>
    public MessagingDescription Messaging { get; } = new(Topic: ModuleNameDbContext.Schema, Publications: [], Subscriptions: []);

    public IReadOnlyList<string> Permissions => ModuleNamePermissions.All;

    /// <summary>The API's registration: endpoints' handlers, options, persistence, outbox publishing.</summary>
    public void AddApi(IHostApplicationBuilder builder)
    {
        AddCore(builder);
//-:cnd:noEmit
#if (withExample)
        builder.Services.AddScoped<CreateModuleNameItemHandler>();
        builder.Services.AddScoped<GetModuleNameItemHandler>();

        // Built-in validation: this call lets the validation source generator emit metadata for this assembly's
        // request types (the documented cross-assembly registration).
        builder.Services.AddValidation();
        builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.TypeInfoResolverChain.Insert(0, ModuleNameJsonContext.Default));
#endif
//+:cnd:noEmit
    }

    /// <summary>Maps <c>/modulename</c> into the versioned API group.</summary>
    public void MapApi(IEndpointRouteBuilder api)
    {
        var module = api.MapGroup("/modulename").WithTags("ModuleName");
//-:cnd:noEmit
#if (withExample)
        CreateModuleNameItemEndpoint.Map(module);
        GetModuleNameItemEndpoint.Map(module);
#endif
//+:cnd:noEmit
        GetModuleNameAuditEndpoint.Map(module);
    }

    /// <summary>The Worker's registration: persistence and the outbox relay.</summary>
    public void AddWorker(IHostApplicationBuilder builder)
    {
        AddCore(builder);
        builder.Services.AddOutboxRelay<ModuleNameDbContext>(Messaging);
    }

    /// <summary>The MigrationService's registration: the <c>modulename</c> schema's migrations.</summary>
    public void AddMigrations(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddModuleDbContext<ModuleNameDbContext>(ModuleNameDbContext.Schema);
        builder.AddMigrations<ModuleNameDbContext>();
    }

    private static void AddCore(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddOptions<ModuleNameOptions>().BindConfiguration(ModuleNameOptions.SectionName).ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<ModuleNameOptions>, ModuleNameOptionsValidator>();
        builder.AddModuleDbContext<ModuleNameDbContext>(ModuleNameDbContext.Schema);
    }
}
