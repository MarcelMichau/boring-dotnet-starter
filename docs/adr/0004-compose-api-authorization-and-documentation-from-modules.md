# 0004. Compose API authorization and documentation from modules

- **Status:** Accepted
- **Date:** 2026-12-07
- **Related:** [API pipeline](../architecture/api-pipeline.md), [ADR 0013](0013-register-entra-applications-as-bicep.md), [ADR 0018](0018-generate-versioned-openapi-with-aspnet-core.md)

## Context

Every endpoint declares the permission it needs. The same declaration has to drive the API's authorization policies, the OpenAPI document and the Entra app registration, so the three can't drift apart.

## Decision

**One permission mapping.**
- The module permission mapping feeds API policies, OpenAPI and Entra.
- The app role adds `.All`, because Entra rejects a role and a delegated scope with the same value.
- The tenant accepts the configured application ID URI for v2 access tokens, whose audience is the API's client ID.

**Docs sign-in.**
- Scalar is a public SPA using authorization code with PKCE and one `/scalar/` callback for every API version.
- The callback uses the app name and the environment's domain, which avoids a deployment cycle between the API and the registration.
- Graph pre-authorization runs separately, because a scope can't be pre-authorized while it's being created. The second write repeats the scopes and token version, because Graph replaces the whole API block.
- Deterministic scope and role IDs keep grants across deploys.

**OpenAPI.** ASP.NET Core generates OpenAPI, and Asp.Versioning supplies the document names for runtime and build-time generation. This avoids Asp.Versioning.OpenApi, which is built on the older OpenAPI.NET model. Asp.Versioning's analyzer rule `AV0030` expects that package's `WithDocumentPerVersion()` on `MapOpenApi()`, so `MapApiDocs` suppresses the rule on that one call.

**Local tokens.** The token script uses the API's user-secrets signing key. It passes disposable settings to `dotnet user-jwts`, so minting a token can't rewrite tracked configuration.

## Consequences

- Adding a permission constant adds the policy, the documented scope and the Entra scope and app role in one change.
- An endpoint without a permission fails the architecture tests.
