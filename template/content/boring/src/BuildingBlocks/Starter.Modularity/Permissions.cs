using Microsoft.AspNetCore.Builder;
using Microsoft.Identity.Web;

namespace Starter.Modularity;

/// <summary>
/// The permission an endpoint requires, e.g. <c>Orders.Write</c>. Read by the architecture tests (every endpoint
/// declares one) and the OpenAPI transformer (per-operation security).
/// </summary>
public sealed record RequiredPermissionMetadata(string Permission)
{
    /// <summary>The delegated scope a user's token carries (<c>scp</c>).</summary>
    public string Scope => Permission;

    /// <summary>The app role a service's token carries (<c>roles</c>). Entra rejects a scope and an app role with the same value (S04).</summary>
    public string AppRole => Permissions.AppRoleFor(Permission);
}

public static class Permissions
{
    /// <summary>
    /// The one place that maps a permission to its app role: <c>Orders.Read</c> → <c>Orders.Read.All</c>. The AppHost uses
    /// the same mapping when it generates the Entra app registration.
    /// </summary>
    public static string AppRoleFor(string permission) => $"{permission}.All";

    /// <summary>
    /// Requires an authenticated caller holding the permission: the scope (users) or the app role (services).
    /// Uses Microsoft.Identity.Web's scope-or-app-permission requirement, which reads <c>scp</c>/<c>roles</c> claims.
    /// </summary>
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission) where TBuilder : IEndpointConventionBuilder
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(permission);

        var required = new RequiredPermissionMetadata(permission);
        return builder
            .RequireAuthorization()
            .RequireScopeOrAppPermission([required.Scope], [required.AppRole])
            .WithMetadata(required);
    }
}
