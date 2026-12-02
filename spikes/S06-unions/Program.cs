var builder = WebApplication.CreateBuilder(args);
builder.Services.AddOpenApi();
builder.Services.AddSingleton<CancelOrderHandler>();

var app = builder.Build();
app.MapOpenApi();

app.MapPost("/orders/{id}/cancel", IResult (int id, CancelOrderHandler handler) =>
    handler.Handle(id) switch
    {
        CancelledOrder order => TypedResults.Ok(order),
        NotFoundError => TypedResults.Problem(statusCode: 404),
        ConflictError => TypedResults.Problem(statusCode: 409),
        PreconditionFailedError => TypedResults.Problem(statusCode: 412),
    })
    .Produces<CancelledOrder>()
    .ProducesProblem(404)
    .ProducesProblem(409)
    .ProducesProblem(412);

app.Run();

internal union CancelOrderResult(CancelledOrder, NotFoundError, ConflictError, PreconditionFailedError);
internal union CancelOutcome(OrderCancelled, ConflictError);

internal sealed class CancelOrderHandler
{
    public CancelOrderResult Handle(int id)
    {
        if (id == 0)
            return new NotFoundError();

        if (id == 412)
            return new PreconditionFailedError();

        return new Order(id).Cancel() switch
        {
            OrderCancelled cancelled => new CancelledOrder(cancelled.Id),
            ConflictError conflict => conflict,
        };
    }
}

internal sealed record Order(int Id)
{
    public CancelOutcome Cancel()
    {
        if (Id == 409)
            return new ConflictError();

        return new OrderCancelled(Id);
    }
}

internal sealed record CancelledOrder(int Id);
internal sealed record OrderCancelled(int Id);
internal sealed record NotFoundError;
internal sealed record ConflictError;
internal sealed record PreconditionFailedError;
