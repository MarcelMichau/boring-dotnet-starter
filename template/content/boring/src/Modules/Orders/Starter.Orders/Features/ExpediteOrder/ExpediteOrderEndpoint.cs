using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Starter.Modularity;
using Starter.Modularity.Features;
using Starter.Orders.Contracts;
using Starter.SharedKernel;

namespace Starter.Orders.Features.ExpediteOrder;

internal static class ExpediteOrderEndpoint
{
    public static void Map(IEndpointRouteBuilder orders) =>
        orders.MapPost("/{id:guid}/expedite", async Task<IResult> (Guid id, IfMatch? ifMatch, ExpediteOrderHandler handler, CancellationToken ct) =>
                await handler.HandleAsync(new ExpediteOrder(id, ifMatch!), ct) switch   // RequireIfMatch guarantees the header
                {
                    VersionedOrder expedited => TypedResults.Ok(expedited.Order).WithETag(expedited.ETag),
                    NotFoundError e => e.ToProblem(),
                    ConflictError e => e.ToProblem(),
                    PreconditionFailedError e => e.ToProblem(),
                })
            .WithName("ExpediteOrder")
            .WithSummary("Switch an order to express handling (behind the Orders.ExpressCheckout flag)")
            .RequirePermission(OrdersPermissions.Write)
            .RequireFeature(OrdersFeatures.ExpressCheckout)
            .RequireIfMatch()
            .Produces<OrderResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
}
