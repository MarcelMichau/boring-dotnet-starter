using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Starter.Modularity;
using Starter.Orders.Contracts;
using Starter.SharedKernel;

namespace Starter.Orders.Features.GetOrder;

internal static class GetOrderEndpoint
{
    public static void Map(IEndpointRouteBuilder orders) =>
        orders.MapGet("/{id:guid}", async Task<IResult> (Guid id, GetOrderHandler handler, CancellationToken ct) =>
                await handler.HandleAsync(id, ct) switch
                {
                    VersionedOrder found => TypedResults.Ok(found.Order).WithETag(found.ETag),
                    NotFoundError e => e.ToProblem(),
                })
            .WithName("GetOrder")
            .WithSummary("Get an order (returns its ETag)")
            .RequirePermission(OrdersPermissions.Read)
            .Produces<OrderResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);
}
