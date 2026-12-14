# 0018. Generate versioned OpenAPI 3.2 documents with ASP.NET Core and Scalar

- **Status:** Accepted
- **Date:** 2026-12-02
- **Related:** [API pipeline: versioning and OpenAPI](../reference/api.md#versioning-aspversioning-10x), [ADR 0004](0004-compose-api-authorization-and-documentation-from-modules.md)

## Context

The API uses URL-segment versioning with Asp.Versioning 10. It needs one OpenAPI document per version, generated at runtime and at build time (committed, with CI failing on drift), and a dev docs UI that signs in with Entra.

## Decision

- Asp.Versioning.Http and Asp.Versioning.Mvc.ApiExplorer supply versioning and the API Explorer version groups.
- ASP.NET Core 11's document-name resolver (`IAdditionalOpenApiDocumentNameResolver`) creates one document per version group, in place of Asp.Versioning.OpenApi.
- Use ASP.NET Core 11's default, **OpenAPI 3.2**.
- Scalar is the docs UI. It signs in with authorization code and PKCE as a public client, with the exact redirect URI `/scalar/` for every version page. The dev SPA registration matches it.
- `AV0030` is suppressed only on `MapOpenApi()`, because the analyzer expects `WithDocumentPerVersion()` from the omitted package.

## Alternatives considered

- **Asp.Versioning.OpenApi**, as originally designed. Restore fails with `NU1107`: Microsoft.AspNetCore.OpenApi 11 requires Microsoft.OpenApi 3.x, and Asp.Versioning.OpenApi 10.2.3 requires 2.x. Pinning the output to 3.0 or 3.1 doesn't change the dependency ranges.
- **Swagger UI**, or emitting OpenAPI 3.0. Not needed, because Scalar renders 3.2.

## Consequences

- Revisit Asp.Versioning.OpenApi when a release targets the OpenAPI.NET 3.x object model.
- Scalar's default redirect is the current page, such as `/scalar/v1`, which would need a registration per version. The explicit `/scalar/` avoids that.
- Scalar tracks its current release under a recorded early-development exception to the two-week package rule. Review it before the first template release.

## Evidence

Spike S09 (2026-12-02), on Asp.Versioning.Http 10.2.3, Microsoft.AspNetCore.OpenApi 11.0.0 and Scalar.AspNetCore 3.4.1. With the resolver, build-time generation wrote one document per version, as 3.1 and as 3.2. At runtime `/openapi/v1.json` and `/openapi/v2.json` each held only their own routes, and `/openapi/v3.json` returned 404. In a headless browser, Scalar sent an authorization-code request with an `S256` challenge and a matching verifier, and no client secret. The token exchange was simulated with dummy IDs. An interactive sign-in against live Entra hasn't been exercised.

The spike code was in `spikes/S09-openapi` up to commit `2129602`.
