using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Identity.Web;
using Starter.SharedKernel;

namespace Starter.Modularity;

/// <summary>
/// Scoped actor of the current unit of work: set explicitly (messages, jobs, tests) or read from the request's token.
/// </summary>
internal sealed class CurrentActor(IHttpContextAccessor? httpContextAccessor = null) : ICurrentActor, IActorContext
{
    private Actor? _actor;

    public Actor Actor => _actor ??= FromToken(httpContextAccessor?.HttpContext?.User)
        ?? throw new InvalidOperationException("This unit of work has no actor: no authenticated caller and none set through IActorContext.");

    public void Use(Actor actor) => _actor = actor;

    /// <summary>
    /// <c>oid</c> identifies users and services. A token with a scope claim is a user (delegated); one without is a service.
    /// </summary>
    internal static Actor? FromToken(ClaimsPrincipal? user)
    {
        if (user?.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        var id = user.GetObjectId() ?? user.FindFirst("sub")?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (id is null)
        {
            return null;
        }

        var isUser = user.HasClaim(c => c.Type is ClaimConstants.Scp or ClaimConstants.Scope);
        var clientApp = user.FindFirst("azp")?.Value ?? user.FindFirst("appid")?.Value;
        return new Actor(id, isUser ? ActorType.User : ActorType.Service, clientApp);
    }
}

public static class CurrentActorRegistration
{
    /// <summary>Registers <see cref="ICurrentActor"/> and <see cref="IActorContext"/> (one scoped instance).</summary>
    public static IServiceCollection AddCurrentActor(this IServiceCollection services)
    {
        services.TryAddScoped<CurrentActor>(provider => new CurrentActor(provider.GetService<IHttpContextAccessor>()));
        services.TryAddScoped<ICurrentActor>(provider => provider.GetRequiredService<CurrentActor>());
        services.TryAddScoped<IActorContext>(provider => provider.GetRequiredService<CurrentActor>());
        return services;
    }
}
