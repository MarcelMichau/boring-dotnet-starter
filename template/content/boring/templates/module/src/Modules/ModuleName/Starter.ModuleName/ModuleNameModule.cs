using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
//#if (workflows)
using Microsoft.DurableTask;
//#endif
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Starter.Messaging;
using Starter.Modularity.Jobs;
using Starter.Modularity.Persistence;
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
/// The ModuleName module's entry point: the only public type (rule 6). Each host registers it explicitly with one line
/// (rule 10): <c>builder.AddModuleName()</c> + <c>api.MapModuleName()</c> in the API, <c>builder.AddModuleNameWorker()</c>
/// in the Worker and <c>builder.AddModuleNameMigrations()</c> in the MigrationService. The AppHost lists
/// <see cref="Messaging"/>, <see cref="Jobs"/> and the module's permissions in <c>Modules.cs</c>.
/// </summary>
public static class ModuleNameModule
{
    /// <summary>The module's name: its SQL schema, Service Bus topic and subscription name.</summary>
    public const string Name = ModuleNameDbContext.Schema;

    /// <summary>
    /// Topic <c>modulename</c>, no subscriptions yet. To consume an integration event, add a subscription with its subject
    /// here and register the handler in <see cref="AddModuleNameWorker"/> (rule 13).
    /// </summary>
    public static MessagingDescription Messaging { get; } = new(Topic: Name, Subscriptions: []);

    /// <summary>
    /// The module's jobs: the AppHost declares a Container Apps Job for each, the Worker runs them. Add a
    /// <c>JobDescription</c> here and its registration in <see cref="AddModuleNameJob"/>.
    /// </summary>
    public static IReadOnlyList<JobDescription> Jobs { get; } = [];

    /// <summary>The API's registration: endpoints' handlers, options, persistence, outbox publishing.</summary>
    public static IHostApplicationBuilder AddModuleName(this IHostApplicationBuilder builder)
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
        return builder;
    }

    /// <summary>Maps <c>/modulename</c> into the versioned API group.</summary>
    public static IEndpointRouteBuilder MapModuleName(this IEndpointRouteBuilder api)
    {
        var module = api.MapGroup("/modulename").WithTags("ModuleName");
//-:cnd:noEmit
#if (withExample)
        CreateModuleNameItemEndpoint.Map(module);
        GetModuleNameItemEndpoint.Map(module);
#endif
//+:cnd:noEmit
        GetModuleNameAuditEndpoint.Map(module);
        return api;
    }

    /// <summary>The Worker's registration: persistence, the outbox relay, the subscriptions and their consumers.</summary>
    public static IHostApplicationBuilder AddModuleNameWorker(this IHostApplicationBuilder builder)
    {
        AddCore(builder);
        builder.Services.AddModuleMessaging<ModuleNameDbContext>(Messaging);
        return builder;
    }

    /// <summary>The Worker's job host: the named job from <see cref="Jobs"/> and what it needs.</summary>
    public static IHostApplicationBuilder AddModuleNameJob(this IHostApplicationBuilder builder, string name)
    {
        AddCore(builder);
        switch (name)
        {
            // case SomeJob.Name:
            //     builder.Services.AddJob<SomeJob>(name);
            //     break;
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, "ModuleName has no job with this name.");
        }
    }

    //#if (workflows)
    /// <summary>The Worker's Durable Task registration: the module's orchestrations and activities (Workflows/).</summary>
    public static DurableTaskRegistry AddModuleNameWorkflows(this DurableTaskRegistry workflows)
    {
        ArgumentNullException.ThrowIfNull(workflows);
        return workflows;
    }

    //#endif
    /// <summary>The MigrationService's registration: the <c>modulename</c> schema's migrations.</summary>
    public static IHostApplicationBuilder AddModuleNameMigrations(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddModuleDbContext<ModuleNameDbContext>(ModuleNameDbContext.Schema);
        builder.AddMigrations<ModuleNameDbContext>();
        return builder;
    }

    private static void AddCore(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddOptions<ModuleNameOptions>().BindConfiguration(ModuleNameOptions.SectionName).ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<ModuleNameOptions>, ModuleNameOptionsValidator>();
        builder.AddModuleDbContext<ModuleNameDbContext>(ModuleNameDbContext.Schema);
    }
}
