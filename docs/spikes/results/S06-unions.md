# S06 — C# 15 unions and minimal API response metadata

- **Date**: 2026-12-02
- **Outcome**: pass
- **Versions**: .NET SDK 11.0.100, C# 15.0, Microsoft.AspNetCore.OpenApi 11.0.0. Aspire was not needed.

## What was tested

A minimal cancellation endpoint maps each case of `CancelOrderResult` to an HTTP result using an exhaustive switch. The handler maps `CancelOutcome` from the domain method into the handler union. Both layers return case values using implicit union conversions.

## Evidence

- `dotnet build spikes/S06-unions/S06.csproj` succeeded with zero warnings and errors, with nullable analysis and `TreatWarningsAsErrors` enabled.
- Temporarily adding `ForbiddenError` to `CancelOrderResult` without changing the endpoint produced `error CS8509`, naming the unhandled `ForbiddenError`, and exit code 1. The restored source built cleanly again.
- With the app running on loopback, `POST /orders/{id}/cancel` returned 200, 404, 409 and 412 for IDs 1, 0, 409 and 412 respectively. `/openapi/v1.json` listed all four responses, with `application/json` for 200 and `application/problem+json` for each error.

## Surprises / differences from the design docs

The route delegate uses an explicit `IResult` return type so the switch can return different `TypedResults` types. It declares `.Produces<CancelledOrder>()` for the success body and `.ProducesProblem(...)` for each error status. These are built-in APIs. The current [C# union reference](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/builtin-types/union) and [ASP.NET Core OpenAPI metadata docs](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/openapi/include-metadata?view=aspnetcore-11.0) match the observed behavior. No Aspire API was exercised.

## Proposed design changes (needs user approval)

None.

## Cleanup done

Stopped the loopback app and reverted the temporary union case. No cloud resources were created.
