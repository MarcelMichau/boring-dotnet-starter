# API conventions

Use this reference when calling an endpoint or defining a new one. See [request processing](../concepts/api-lifecycle.md) for middleware order and [permissions](permissions.md) for access checks.

## Versioning (Asp.Versioning 10.x)

- Packages: `Asp.Versioning.Http` and `Asp.Versioning.Mvc.ApiExplorer`. The released `Asp.Versioning.OpenApi` 10.x depends on OpenAPI.NET 2.x and cannot restore with ASP.NET Core 11's OpenAPI.NET 3.x dependency.
- URL segment `/v{version:apiVersion}/…`; one API-wide version set; `ReportApiVersions`.
- Policy: additive changes stay in the current version; a breaking change adds only that endpoint under `v2`; unchanged endpoints map to both; the old version is deprecated with a Sunset header; at most two live versions.

## OpenAPI & Scalar

- `Microsoft.AspNetCore.OpenApi` uses `AddOpenApiCore()` and an `IAdditionalOpenApiDocumentNameResolver` that reads version groups from Asp.Versioning's `IApiVersionDescriptionProvider`. Runtime and build-time generation use the same document names, one per API version.
- Use .NET 11's **OpenAPI 3.2** default. Scalar renders it and completes the authorization-code flow with PKCE ([ADR 0018](../adr/0018-generate-versioned-openapi-with-aspnet-core.md)).
- Transformers add: OAuth2 security scheme (Entra auth code + PKCE), per-operation security from the endpoint's permission, ProblemDetails responses for documented errors, `Idempotency-Key` / `If-Match` headers where required.
- **Build-time generation** (`Microsoft.Extensions.ApiDescription.Server`) writes `openapi/v1.json` into the repo; CI fails if it differs from the committed file. The settings are in the API's project file:
  - The build runs the API's startup in the `Production` environment with a mock server. It needs no database or Azure connection. An API that throws at startup fails the build.
  - It is off when `CI=true`, so a CI build can't hide drift, and for publishes and builds for a specific runtime. Those can target another architecture, whose output the generator can't load.
  - Gap filled: the package regenerates only when the API's own assembly changes. The `InvalidateOpenApiDocuments` target also covers the referenced module and building-block assemblies, `appsettings.json` and the document itself.
  - The package names a second version's file `v1_v2.json`.
- **Scalar** and `/openapi` are mapped only when `Api:Docs:Enabled` (local + dev on, prod off). In dev, Scalar signs in via the docs client with PKCE `S256` and the configured `/scalar/` callback. The authority defaults to `AzureAd:Instance` plus `AzureAd:TenantId`; `Api:Docs:OAuth:Authority` (an absolute `https` URL such as `https://contoso.ciamlogin.com/<tenant-id>`) overrides it for a docs client in another tenant.

## Validation

- Built-in minimal API validation (`AddValidation()`, Microsoft.Extensions.Validation): DataAnnotations, `IValidatableObject`, .NET 11 async validators only where I/O is truly needed.
- Shape → 400 (validation). Business rules → domain union → 409/422. Uniqueness → database constraint.

## Idempotency (create-style POST)

- Endpoints opt in with `.RequireIdempotencyKey()`; the template applies it to every create endpoint (e.g. `POST /v1/orders`). Header: `Idempotency-Key` (client-generated, e.g. a UUID).
- Store: `platform.IdempotencyRecords` (small DbContext owned by `Starter.Platform`, behind the `IIdempotencyStore` the filter in `Starter.Modularity` uses; infrastructure, not business data), PK `(CallerId, Key)`, with request hash, status, response status/body/headers, `ExpiresAt` (24h).
- Flow (endpoint filter):

  | Situation | Result |
  | --- | --- |
  | Header missing on an idempotent endpoint | 400 |
  | New key | Record `InProgress` (60s lease, `IdempotencyEndpoints.Lease`, public so a handler can keep its own deadline inside it) → run handler → store response, `Completed` |
  | Same key, same request, `Completed` | Replay stored response (same status, body, `Location`, `ETag`) + `Idempotency-Replayed: true` header |
  | Same key, different request body | 422 (`code: idempotency.key-reused`) |
  | Same key, still `InProgress` | 409 (`code: idempotency.in-progress`), `Retry-After: 1` |
  | Handler returns 5xx / throws | Record deleted, so the client can retry |

- Known gap: a crash after the business commit but before the response is stored lets an expired lease re-run the request. Accepted: the window is milliseconds, and create handlers can additionally use natural keys.
- Housekeeping job deletes expired records.

## Optimistic concurrency (ETag / If-Match)

- Aggregates carry a SQL `rowversion` mapped as the EF Core concurrency token.
- `GET` of a single resource returns `ETag: "<rowversion, base64>"`; every successful state change returns the new ETag.
- **Every state change to an existing resource** (`PUT`, `PATCH`, `DELETE`, and action endpoints like `POST /v1/orders/{id}/cancel`) declares `.RequireIfMatch()`:
  - Missing `If-Match` → 428 Precondition Required.
  - The handler applies the client's version as the original concurrency value; `DbUpdateConcurrencyException` → `PreconditionFailedError` union case → 412.
- Architecture test (rule 10): every non-GET endpoint with a route parameter named `id` (any case) or ending in `Id` declares `.RequireIfMatch()`. So nested commands such as `POST /quotes/{id}/lines`, which change the existing aggregate, need the parent's ETag; an `Idempotency-Key` can't replace it.

## Errors (ProblemDetails everywhere)

| Status | Source |
| --- | --- |
| 400 | Validation failure, malformed JSON, missing `Idempotency-Key` |
| 401 / 403 | Authentication / authorization (incl. `ForbiddenError`) |
| 404 | `NotFoundError` |
| 409 | `ConflictError`, idempotent request in progress |
| 412 | `PreconditionFailedError` (stale ETag) |
| 422 | `RuleBrokenError`, idempotency key reused with a different request |
| 428 | Missing `If-Match` |
| 429 | Rate limit, with `Retry-After` |
| 500 | Unexpected exception — no internals in the response |
| 503 | `UnavailableError` for an expected temporary outage, with optional positive `Retry-After` in whole seconds. Release any idempotency claim. |
| 504 | Request timeout |

- Every ProblemDetails carries `traceId` and, for known errors, a stable `code` (e.g. `orders.already-shipped`).

## JSON

- System.Text.Json, camelCase, enums as strings (each module's source-generated context sets `UseStringEnumConverter`), strict number handling (`JsonNumberHandling.Strict`: numbers aren't read from strings, and OpenAPI types them as `integer`/`number` rather than `integer | string`), source-generated contexts per module chained via `TypeInfoResolverChain`.
- DTO records per feature; domain types never serialised. Unknown request properties ignored.

## Rate limiting & timeouts

- Built-in rate limiter: token bucket per caller object ID (`oid`), limits from configuration, in-memory per replica (abuse guard, not quota).
- Built-in request timeouts: default 30s, per-endpoint override; cancellation flows into EF Core.

## Health

- `/health/live` (process only), `/health/ready` (SQL). Anonymous, no details, mapped in every environment (Aspire's default maps them in Development only). Wired to Container Apps probes by the AppHost.

## Conventions for module endpoints

- Pagination: cursor-based `?limit=50&cursor=…` → `{ items, nextCursor }`, max 100.
- Create → 201 + `Location` + `ETag`; async-accepted work → 202 + status URL.
- `HybridCache` explicitly in handlers where useful; no output caching. It runs in memory per replica; a Redis L2 is added when a module needs a cache shared across replicas (README, "Caching"), not by default (nothing used it, and Azure Managed Redis is a paid resource in both environments).
- `TypedResults` everywhere; `.ProducesProblem(...)` for union error cases.
