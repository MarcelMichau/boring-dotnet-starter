using Starter.Messaging;
using Starter.Modularity;

namespace Starter.Modules;

/// <summary>
/// Every module, listed explicitly once (design-solution-layout.md, "Module registration"). The hosts register what
/// each module asks for, and the AppHost provisions its topic, subscriptions, jobs and permissions. No assembly
/// scanning: a module not listed here isn't part of the application, and the architecture tests fail until it is.
/// </summary>
public static class ModuleCatalog
{
    /// <summary>One line per module (`dotnet new boring-module` prints it).</summary>
    public static IReadOnlyList<IModule> All { get; } =
    [
        //#if (sampleModule)
        new Starter.Orders.OrdersModule(),
        //#endif
    ];

    private static readonly Lazy<IntegrationEventRegistry> s_messaging = new(() => new([.. All.Select(module => module.Messaging)]));

    /// <summary>Validated integration-event declarations shared by provisioning, publishing and dispatch.</summary>
    public static IntegrationEventRegistry Messaging => s_messaging.Value;

    /// <summary>Every module's permissions.</summary>
    public static IReadOnlyList<string> Permissions => [.. All.SelectMany(module => module.Permissions)];
}
