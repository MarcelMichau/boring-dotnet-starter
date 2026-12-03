using Starter.Messaging;
using Starter.Modularity.Jobs;
//#if (sampleModule)
using Starter.Orders;
using Starter.Orders.Contracts;
//#endif

namespace Starter.AppHost;

/// <summary>
/// The modules the AppHost provisions for, registered explicitly like in every other host (one line per module, which
/// <c>dotnet new boring-module</c> prints): their Service Bus topology and their permissions, which become the API
/// app registration's scopes and app roles.
/// </summary>
internal static class Modules
{
    public static IReadOnlyList<MessagingDescription> Messaging { get; } =
    [
        //#if (sampleModule)
        OrdersModule.Messaging,
        //#endif
    ];

    /// <summary>The modules' jobs: one Container Apps Job each (Infrastructure/Jobs.cs).</summary>
    public static IReadOnlyList<JobDescription> Jobs { get; } =
    [
        //#if (sampleModule)
        .. OrdersModule.Jobs,
        //#endif
    ];

    public static IReadOnlyList<string> Permissions { get; } =
    [
        //#if (sampleModule)
        .. OrdersPermissions.All,
        //#endif
    ];

    /// <summary>App roles for services: the same mapping RequirePermission uses (<c>Orders.Read</c> → <c>Orders.Read.All</c>).</summary>
    public static IReadOnlyList<string> AppRoles { get; } = [.. Permissions.Select(Starter.Modularity.Permissions.AppRoleFor)];
}
