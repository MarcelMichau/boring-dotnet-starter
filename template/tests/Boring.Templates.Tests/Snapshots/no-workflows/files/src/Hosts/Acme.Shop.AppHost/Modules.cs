using Acme.Shop.Messaging;
using Acme.Shop.Modularity.Jobs;
using Acme.Shop.Orders;
using Acme.Shop.Orders.Contracts;

namespace Acme.Shop.AppHost;

/// <summary>
/// The modules the AppHost provisions for, registered explicitly like in every other host (one line per module, which
/// <c>dotnet new boring-module</c> prints): their Service Bus topology and their permissions, which become the API
/// app registration's scopes and app roles.
/// </summary>
internal static class Modules
{
    public static IReadOnlyList<MessagingDescription> Messaging { get; } =
    [
        OrdersModule.Messaging,
    ];

    /// <summary>The modules' jobs: one Container Apps Job each (Infrastructure/Jobs.cs).</summary>
    public static IReadOnlyList<JobDescription> Jobs { get; } =
    [
        .. OrdersModule.Jobs,
    ];

    public static IReadOnlyList<string> Permissions { get; } =
    [
        .. OrdersPermissions.All,
    ];

    /// <summary>App roles for services: the same mapping RequirePermission uses (<c>Orders.Read</c> → <c>Orders.Read.All</c>).</summary>
    public static IReadOnlyList<string> AppRoles { get; } = [.. Permissions.Select(Acme.Shop.Modularity.Permissions.AppRoleFor)];
}
