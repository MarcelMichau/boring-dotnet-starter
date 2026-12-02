# S09 — API versioning, OpenAPI and Scalar

- **Date**: 2026-12-02
- **Outcome**: fail for the planned package combination
- **Versions**: .NET SDK 11.0.100, Asp.Versioning.Http 10.2.3, Asp.Versioning.Mvc.ApiExplorer 10.2.1, Asp.Versioning.OpenApi 10.2.3, Microsoft.AspNetCore.OpenApi and Microsoft.Extensions.ApiDescription.Server 11.0.0, Scalar.AspNetCore 3.4.1

## What was tested

Attempted to restore the planned .NET 11 package combination in a minimal API spike.

## Evidence

- `dotnet build spikes/S09-openapi/S09.csproj` failed during NuGet restore with `NU1107`. [Microsoft.AspNetCore.OpenApi 11.0.0](https://www.nuget.org/packages/Microsoft.AspNetCore.OpenApi/11.0.0) requires Microsoft.OpenApi `>= 3.11.0, < 4.0.0`. [Asp.Versioning.OpenApi 10.2.3](https://www.nuget.org/packages/Asp.Versioning.OpenApi/10.2.3) requires `>= 2.7.5, < 3.0.0`.
- The compiler, build-time document generator, Scalar rendering and PKCE checks were not reached.

## Surprises / differences from the design docs

ASP.NET Core 11 moved to a new major version of the OpenAPI object model. The latest stable Asp.Versioning.OpenApi release checked in this spike targets the previous object model. Changing the output document version to 3.0 or 3.1 does not change the NuGet dependency ranges. [ASP.NET Core 11 breaking change](https://learn.microsoft.com/en-us/aspnet/core/breaking-changes/11/microsoft-openapi-3x)

## Proposed design changes (needs user approval)

Keep .NET 11, URL segment versioning and the Asp.Versioning HTTP and API Explorer packages. Try registering one named document per supported API version using ASP.NET Core's `AddOpenApi` and the API Explorer groups. Keep the 3.1 pin for the first run, then exercise Scalar with both 3.1 and 3.2. Check build-time generation and the PKCE configuration before adopting the fallback. [ASP.NET Core OpenAPI generation](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/openapi/aspnetcore-openapi)

## Cleanup done

Restore failed before starting the app. No containers, Azure resources or Entra app registrations were created.
