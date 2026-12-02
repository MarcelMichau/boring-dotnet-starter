using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Starter.Modularity;
using Starter.Orders.Contracts;
using Starter.SharedKernel;

namespace Starter.Orders.Features.GetOrderAudit;

internal static class GetOrderAuditEndpoint
{
    public static void Map(IEndpointRouteBuilder orders) =>
        orders.MapGet("/{id:guid}/audit", async Task<IResult> (Guid id, int? limit, string? cursor, GetOrderAuditHandler handler, CancellationToken ct) =>
            {
                // Paging parameters are request shape: invalid values are a 400 validation problem, like any other field.
                var size = limit ?? GetOrderAuditHandler.DefaultLimit;
                AuditCursor? after = null;
                var errors = new Dictionary<string, string[]>();
                if (size is < 1 or > GetOrderAuditHandler.MaxLimit)
                {
                    errors["limit"] = [$"limit must be between 1 and {GetOrderAuditHandler.MaxLimit}."];
                }

                if (cursor is not null && !AuditCursor.TryDecode(cursor, out after))
                {
                    errors["cursor"] = ["The cursor is not one this API returned."];
                }

                if (errors.Count > 0)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                return await handler.HandleAsync(id, size, after, ct) switch
                {
                    AuditPage page => TypedResults.Ok(page),
                    NotFoundError e => e.ToProblem(),
                };
            })
            .WithName("GetOrderAudit")
            .WithSummary("Get an order's audit trail, newest first")
            .RequirePermission(OrdersPermissions.AuditRead)
            .Produces<AuditPage>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);
}
