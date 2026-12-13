# 0015. Model expected failures as C# unions

- **Status:** Accepted
- **Date:** 2026-12-02
- **Related:** [Solution layout: failure handling](../architecture/solution-layout.md)

## Context

Handlers and domain methods have expected outcomes other than success, such as not found, conflict and stale ETag. These should be values the compiler checks, not exceptions. Result and mediator libraries are out because the template uses Microsoft libraries and language features first.

## Decision

- Expected failures are C# 15 unions, for example `union CancelOrderResult(CancelledOrder, NotFoundError, ConflictError, PreconditionFailedError)`. Domain methods use their own smaller unions with implicit conversions.
- Endpoints map each case to an HTTP result with an exhaustive `switch` and no catch-all arm. Adding a case fails the build (`CS8509` with warnings as errors) until every switch handles it.
- The route delegate returns `IResult` and declares its responses with `.Produces<T>()` and `.ProducesProblem(...)`, so OpenAPI lists every outcome.
- Never return `default` for a union. A default union holds null and throws `SwitchExpressionException`.

## Alternatives considered

- **Closed hierarchies** (also C# 15). Unions read more naturally with implicit conversions.
- **A small hand-written result type** in SharedKernel. Not needed once unions worked.

## Consequences

Expected failures never go through exception handling. `IExceptionHandler` and ProblemDetails remain only for unexpected errors.

## Evidence

Spike S06 (2026-12-02), on .NET SDK 11.0.100 and C# 15. The endpoint built cleanly with nullable analysis and warnings as errors. Adding a union case without handling it produced `CS8509` and exit code 1. At runtime the endpoint returned 200, 404, 409 and 412, and the OpenAPI document listed all four, with `application/problem+json` for each error.

The spike code was in `spikes/S06-unions` up to commit `2129602`.
