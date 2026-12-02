namespace Starter.SharedKernel;

/// <summary>Who an actor is, for the audit trail and telemetry (design-audit.md).</summary>
public enum ActorType
{
    User,
    Service,
    System,
}

/// <summary>
/// The user, service or job behind the current unit of work.
/// </summary>
/// <param name="Id">Entra object ID (<c>oid</c>) for users and services; the job name for scheduled jobs.</param>
/// <param name="Type">User, service or system.</param>
/// <param name="ClientAppId">The calling application (<c>azp</c>), when known.</param>
/// <param name="OnBehalfOfId">The original requester when the Worker acts on an earlier request (<c>initiated-by</c>).</param>
public sealed record Actor(string Id, ActorType Type, string? ClientAppId = null, string? OnBehalfOfId = null)
{
    /// <summary>The person or service whose request started this chain of work.</summary>
    public string InitiatorId => OnBehalfOfId ?? Id;
}

/// <summary>
/// The actor of the current unit of work, scoped per request or message. API: from the token. Worker consumers: the
/// Worker on behalf of <c>initiated-by</c>. Jobs: the job name. Tests: set explicitly.
/// </summary>
public interface ICurrentActor
{
    /// <summary>The current actor; throws when the unit of work has none (a bug, not an expected failure).</summary>
    Actor Actor { get; }
}

/// <summary>
/// Sets the actor for units of work that don't come from an HTTP request: message handling, jobs, tests.
/// </summary>
public interface IActorContext
{
    void Use(Actor actor);
}
