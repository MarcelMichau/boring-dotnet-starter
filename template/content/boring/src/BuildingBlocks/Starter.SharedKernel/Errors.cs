namespace Starter.SharedKernel;

// Shared expected-failure cases. Handlers and domain methods return them as cases of C# 15 unions,
// e.g. `union CancelOrderResult(CancelledOrder, NotFoundError, ConflictError, PreconditionFailedError)`.
// Starter.Modularity maps each one to a ProblemDetails status code with ToProblem() (design-solution-layout.md).

/// <summary>The resource does not exist (404).</summary>
/// <param name="Resource">Resource kind, e.g. "order".</param>
/// <param name="Id">The identifier that was looked up.</param>
public sealed record NotFoundError(string Resource, string Id);

/// <summary>The request conflicts with the resource's current state (409).</summary>
/// <param name="Code">Stable machine-readable code, e.g. "orders.already-shipped".</param>
/// <param name="Detail">Human-readable explanation.</param>
public sealed record ConflictError(string Code, string Detail);

/// <summary>A business rule rejected the request (422).</summary>
/// <param name="Code">Stable machine-readable code.</param>
/// <param name="Detail">Human-readable explanation.</param>
public sealed record RuleBrokenError(string Code, string Detail);

/// <summary>The caller is authenticated but may not do this to this resource (403).</summary>
/// <param name="Code">Stable machine-readable code.</param>
/// <param name="Detail">Human-readable explanation.</param>
public sealed record ForbiddenError(string Code, string Detail);

/// <summary>The If-Match ETag is stale (412).</summary>
/// <param name="Resource">Resource kind.</param>
/// <param name="Id">The identifier of the resource.</param>
public sealed record PreconditionFailedError(string Resource, string Id);
