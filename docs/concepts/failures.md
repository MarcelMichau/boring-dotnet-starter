# Expected failures

An expected business failure is part of a handler’s return type. The endpoint maps each possible result to the [HTTP response](../reference/api.md#errors-problemdetails-everywhere) the caller receives.

## Expected failures: C# 15 unions

Conventions:

- **Shared error cases** live in `Starter.SharedKernel` as sealed records: `NotFoundError`, `ConflictError`, `RuleBrokenError`, `ForbiddenError`, `PreconditionFailedError`, `UnavailableError`. Module-specific error records are allowed inside the module.
- **Domain methods** that can fail return a small union of the success fact and the error(s), e.g. `union CancelOutcome(OrderCancelled, ConflictError)`.
- **Each handler declares its own result union** listing every outcome, e.g. `union CancelOrderResult(CancelledOrder, NotFoundError, ConflictError, PreconditionFailedError)`. The signature is the documentation.
- **Endpoints switch exhaustively** on the result — no `_` / `var` catch-all arms. With warnings-as-errors, adding a case breaks the build at every unhandled switch.
- **Error → HTTP mapping** is one `ToProblem()` extension per shared error type in `Starter.Modularity` (403, 404, 409, 412, 422, 503 ProblemDetails), so status codes are consistent across modules. `UnavailableError.ToProblem(response)` also takes the response, to set `Retry-After`.
- **Exceptions** remain for the truly unexpected (infrastructure failures, bugs); `IExceptionHandler` turns them into 500 ProblemDetails.
- Never return `default` for a union: a default union holds `null` and a switch on it throws `SwitchExpressionException`.

Example, from the Orders module (`Features/CancelOrder/`, `Persistence/OrdersDbContext.cs`). `LoadForChangeAsync` checks the ETag before any business rule runs, so a stale request gets 412 even if the order was cancelled meanwhile; `TrySaveChangesAsync` still catches a competing update after loading.

```csharp
internal union OrderForChange(Order, NotFoundError, PreconditionFailedError);   // OrdersDbContext.LoadForChangeAsync
internal union CancelOrderResult(VersionedOrder, NotFoundError, ConflictError, PreconditionFailedError);

internal sealed class CancelOrderHandler(OrdersDbContext db, TimeProvider clock)
{
    public async Task<CancelOrderResult> HandleAsync(CancelOrder command, CancellationToken cancellationToken) =>
        await db.LoadForChangeAsync(new OrderId(command.OrderId), command.IfMatch, cancellationToken) switch
        {
            Order order => await CancelAsync(order, command.Reason, cancellationToken),
            NotFoundError missing => missing,
            PreconditionFailedError stale => stale,
        };

    private async Task<CancelOrderResult> CancelAsync(Order order, string reason, CancellationToken cancellationToken)
    {
        if (order.Cancel(reason, clock.GetUtcNow()) is ConflictError conflict)
        {
            return conflict;
        }

        if (await db.TrySaveChangesAsync("order", order.Id.ToString(), cancellationToken) is { } stale)
        {
            return stale;
        }

        return VersionedOrder.From(order);
    }
}

// Endpoint
await handler.HandleAsync(new CancelOrder(id, request.Reason, ifMatch!), ct) switch
{
    VersionedOrder cancelled => TypedResults.Ok(cancelled.Order).WithETag(cancelled.ETag),
    NotFoundError e => e.ToProblem(),
    ConflictError e => e.ToProblem(),
    PreconditionFailedError e => e.ToProblem(),
}
```

Alternative considered: CSharpFunctionalExtensions `Result<T, Error>`. Rejected — adds a dependency to every Domain, the open `Error` base forces catch-all arms (no exhaustiveness), and handler signatures don't show which failures occur.
