using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Starter.Modularity;
using Starter.Orders.Contracts;
using Starter.SharedKernel;

namespace Starter.Orders.Features.CancelOrder;

internal static class CancelOrderEndpoint
{
    public static void Map(IEndpointRouteBuilder orders) =>
        orders.MapPost("/{id:guid}/cancel", async Task<IResult> (Guid id, CancelOrderRequest request, IfMatch? ifMatch, CancelOrderHandler handler, CancellationToken ct) =>
                await handler.HandleAsync(new CancelOrder(id, request.Reason, ifMatch!), ct) switch   // RequireIfMatch guarantees the header
                {
                    VersionedOrder cancelled => TypedResults.Ok(cancelled.Order).WithETag(cancelled.ETag),
                    NotFoundError e => e.ToProblem(),
                    ConflictError e => e.ToProblem(),
                    PreconditionFailedError e => e.ToProblem(),
                })
            .WithName("CancelOrder")
            .WithSummary("Cancel an order")
            .RequirePermission(OrdersPermissions.Write)
            .RequireIfMatch()
            .Produces<OrderResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
}
