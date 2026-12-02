using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Starter.Modularity;
using Starter.Modularity.Idempotency;
using Starter.Orders.Contracts;
using Starter.SharedKernel;

namespace Starter.Orders.Features.PlaceOrder;

internal static class PlaceOrderEndpoint
{
    public static void Map(IEndpointRouteBuilder orders) =>
        orders.MapPost("/", async Task<IResult> (PlaceOrderRequest request, PlaceOrderHandler handler, HttpContext http, CancellationToken ct) =>
                await handler.HandleAsync(request, ct) switch
                {
                    VersionedOrder placed => TypedResults.Created($"{http.Request.PathBase}{http.Request.Path.Value!.TrimEnd('/')}/{placed.Order.Id}", placed.Order)
                        .WithETag(placed.ETag),
                    RuleBrokenError e => e.ToProblem(),
                })
            .WithName("PlaceOrder")
            .WithSummary("Place an order")
            .RequirePermission(OrdersPermissions.Write)
            .RequireIdempotencyKey()
            .Produces<OrderResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
}
