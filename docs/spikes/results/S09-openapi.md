# S09 — API versioning, OpenAPI and Scalar

- **Date**: 2026-12-02
- **Outcome**: pass with the ASP.NET Core document-name resolver and a simulated Entra exchange. The original package combination failed restore.
- **Versions**: .NET SDK 11.0.100, Asp.Versioning.Http 10.2.3, Asp.Versioning.Mvc.ApiExplorer 10.2.1, Microsoft.AspNetCore.OpenApi and Microsoft.Extensions.ApiDescription.Server 11.0.0, Scalar.AspNetCore 3.4.1. Asp.Versioning.OpenApi 10.2.3 was used in the initial failed restore.

## What was tested

Tried the planned packages, then replaced the OpenAPI-specific Asp.Versioning package with the [resolver from upstream issue #1239](https://github.com/dotnet/aspnet-api-versioning/issues/1239#issuecomment-6957610189). Checked runtime routing, build-time documents, and Scalar in headless Edge with OAuth endpoints intercepted by the browser test.

## Evidence

- `dotnet build spikes/S09-openapi/S09.csproj` failed during NuGet restore with `NU1107`. [Microsoft.AspNetCore.OpenApi 11.0.0](https://www.nuget.org/packages/Microsoft.AspNetCore.OpenApi/11.0.0) requires Microsoft.OpenApi `>= 3.11.0, < 4.0.0`. [Asp.Versioning.OpenApi 10.2.3](https://www.nuget.org/packages/Asp.Versioning.OpenApi/10.2.3) requires `>= 2.7.5, < 3.0.0`.
- With the resolver, the same command built with zero warnings and errors and wrote `openapi/v1.json` as OpenAPI 3.1.0. Forcing a rebuild with `OpenApiGenerateDocumentsOptions=--openapi-version OpenApi3_2` and a separate output directory wrote both documents as 3.2.0.
- At runtime, `/openapi/v1.json` contained only `/v1/orders` and `/openapi/v2.json` contained only `/v2/orders/current`. Both API routes returned 200 and `/openapi/v3.json` returned 404. The JSON documents included the Entra authorize and token URLs, the delegated scope, and the security requirement. Running with `--UseDefaultOpenApiVersion=true` exercised ASP.NET Core's 3.2 default.
- Scalar displayed the v1 and v2 operations for both specification versions. Clicking Authorize sent an authorization-code request with the configured client ID, scope, state, and an `S256` challenge. After a simulated redirect, Scalar sent the authorization code and a verifier that hashed to the original challenge. Neither request included a client secret. This verified the browser flow against intercepted requests using dummy IDs. Live Entra sign-in remains for S04.

## Surprises / differences from the design docs

ASP.NET Core 11 moved to a new major version of the OpenAPI object model. The latest stable Asp.Versioning.OpenApi release checked in this spike targets the previous object model. Changing the output document version to 3.0 or 3.1 does not change the NuGet dependency ranges. [ASP.NET Core 11 breaking change](https://learn.microsoft.com/en-us/aspnet/core/breaking-changes/11/microsoft-openapi-3x)

The resolver and Scalar both read version groups from API Explorer. `ConfigureAll<OpenApiOptions>` applies the document version and OAuth transformer to all discovered documents. The spike suppresses `AV0030` only on `MapOpenApi()` because the analyzer expects `WithDocumentPerVersion()` from the omitted package. Build-time and HTTP checks established the same version separation through the resolver.

Scalar initially used the current docs page as its redirect URL, including `/scalar/v1` on that page and `/scalar/` on its landing page. Setting the authorization flow's redirect URI explicitly to `/scalar/` worked from both versioned pages. Match that exact URI in the SPA registration. [Scalar OAuth configuration](https://scalar.com/products/api-references/configuration) · [Entra redirect URI requirements](https://learn.microsoft.com/en-us/entra/identity-platform/reply-url)

## Proposed design changes (needs user approval)

Keep .NET 11, URL segment versioning and Asp.Versioning's HTTP and API Explorer packages. Use the verified ASP.NET Core resolver while the upstream integration depends on OpenAPI.NET 2.x. Use the 3.2 default for both build-time and runtime documents now that Scalar has passed the check. Configure Scalar and the dev SPA registration with the same canonical callback at `/scalar/`. Validate live Entra sign-in in S04.

## Cleanup done

Closed the test browser and stopped both loopback API runs. No containers, Azure resources or Entra app registrations were created.
