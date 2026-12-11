using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SurveyFit.Modularity;
using SurveyFit.Modularity.Idempotency;
using SurveyFit.SharedKernel;
using SurveyFit.Surveys.Contracts;

namespace SurveyFit.Surveys.Features;

internal static class SurveyEndpoints
{
    public static void Map(IEndpointRouteBuilder module)
    {
        module.MapPost("/registration", async Task<IResult> (RegisterRequest request, SurveyHandlers handler, CancellationToken ct) =>
                await handler.RegisterAsync(request, ct) switch
                {
                    RegistrationResponse response => response.IsNewRegistration ? TypedResults.Created("", response) : TypedResults.Ok(response),
                    ForbiddenError error => error.ToProblem(),
                })
            .WithName("RegisterSurveyUser").RequirePermission(SurveysPermissions.Write).RequireIdempotencyKey()
            .Produces<RegistrationResponse>(201).Produces<RegistrationResponse>().ProducesValidationProblem();
        module.MapPost("/", async Task<IResult> (CreateSurveyRequest request, SurveyHandlers handler, HttpContext http, CancellationToken ct) =>
                await handler.CreateAsync(request, ct) switch
                {
                    VersionedSurvey response => TypedResults.Created($"{http.Request.Path.Value!.TrimEnd('/')}/{response.Survey.Id}", response.Survey).WithETag(response.ETag),
                    RuleBrokenError error => error.ToProblem(),
                    ForbiddenError error => error.ToProblem(),
                })
            .WithName("CreateSurvey").RequirePermission(SurveysPermissions.Write).RequireIdempotencyKey()
            .Produces<SurveyResponse>(201).ProducesValidationProblem().ProducesProblem(422).ProducesProblem(403);
        module.MapGet("/{id:int}", async Task<IResult> (int id, SurveyHandlers handler, CancellationToken ct) =>
                await handler.GetAsync(id, ct) switch
                {
                    VersionedSurvey response => TypedResults.Ok(response.Survey).WithETag(response.ETag),
                    NotFoundError error => error.ToProblem(),
                    ForbiddenError error => error.ToProblem(),
                })
            .WithName("GetSurvey").RequirePermission(SurveysPermissions.Read).Produces<SurveyResponse>().ProducesProblem(404).ProducesProblem(403);
        module.MapGet("/user", async Task<IResult> (SurveyHandlers handler, CancellationToken ct) =>
                await handler.ListAsync(ct) switch
                {
                    SurveyResponse[] response => TypedResults.Ok(response),
                    ForbiddenError error => error.ToProblem(),
                })
            .WithName("ListMySurveys").RequirePermission(SurveysPermissions.Read).Produces<SurveyResponse[]>().ProducesProblem(403);
        module.MapDelete("/{id:int}", async Task<IResult> (int id, IfMatch? ifMatch, SurveyHandlers handler, CancellationToken ct) =>
                await handler.DeleteAsync(id, ifMatch!, ct) switch
                {
                    SurveyDeleted => TypedResults.NoContent(),
                    NotFoundError error => error.ToProblem(),
                    ForbiddenError error => error.ToProblem(),
                    PreconditionFailedError error => error.ToProblem(),
                })
            .WithName("DeleteSurvey").RequirePermission(SurveysPermissions.Write).RequireIfMatch().Produces(204).ProducesProblem(404).ProducesProblem(403);
    }
}
