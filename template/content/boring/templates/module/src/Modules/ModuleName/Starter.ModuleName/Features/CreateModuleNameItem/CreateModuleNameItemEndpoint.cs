using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Starter.Modularity;
using Starter.Modularity.Idempotency;
using Starter.ModuleName.Contracts;
using Starter.SharedKernel;

namespace Starter.ModuleName.Features.CreateModuleNameItem;

internal static class CreateModuleNameItemEndpoint
{
    public static void Map(IEndpointRouteBuilder module) =>
        module.MapPost("/items", async Task<IResult> (CreateModuleNameItemRequest request, CreateModuleNameItemHandler handler, HttpContext http, CancellationToken ct) =>
                await handler.HandleAsync(request, ct) switch
                {
                    VersionedModuleNameItem created => TypedResults.Created($"{http.Request.PathBase}{http.Request.Path.Value!.TrimEnd('/')}/{created.Item.Id}", created.Item)
                        .WithETag(created.ETag),
                    ConflictError e => e.ToProblem(),
                })
            .WithName("CreateModuleNameItem")
            .WithSummary("Create an item")
            .RequirePermission(ModuleNamePermissions.Write)
            .RequireIdempotencyKey()
            .Produces<ModuleNameItemResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);
}
