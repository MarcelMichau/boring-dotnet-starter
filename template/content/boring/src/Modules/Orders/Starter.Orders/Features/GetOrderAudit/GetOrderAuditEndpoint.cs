using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Starter.Modularity;
using Starter.Modularity.Audit;
using Starter.Orders.Contracts;
using Starter.SharedKernel;

namespace Starter.Orders.Features.GetOrderAudit;

internal static class GetOrderAuditEndpoint
{
    public static void Map(IEndpointRouteBuilder orders) =>
        orders.MapGet("/{id:guid}/audit", async Task<IResult> (Guid id, int? limit, string? cursor, GetOrderAuditHandler handler, CancellationToken ct) =>
            {
                if (!AuditTrail.TryReadPaging(limit, cursor, out var paging, out var problem))
                {
                    return problem;
                }

                return await handler.HandleAsync(id, paging, ct) switch
                {
                    AuditPage page => TypedResults.Ok(page),
                    NotFoundError e => e.ToProblem(),
                };
            })
            .WithName("GetOrderAudit")
            .WithSummary("Get an order's audit trail, newest first")
            .RequirePermission(OrdersPermissions.AuditRead, OrdersRoles.Auditor)
            .Produces<AuditPage>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);
}
