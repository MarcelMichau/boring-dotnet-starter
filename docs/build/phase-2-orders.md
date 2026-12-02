# Phase 2 — Orders sample module (local only)

- **Date**: 2026-12-02
- **Done means**: `eng/verify-template.sh` passes for every switch combination, with the Orders unit and integration tests running in the default case. `eng/negative-checks.sh` shows each new rule failing when violated.

## What landed

- `Starter.Orders` + `Starter.Orders.Contracts`, removed by `--sample-module false` (solution file and host references are template-conditional).
- Endpoints `POST /v1/orders` (Idempotency-Key), `GET /v1/orders/{id}` (ETag), `POST /v1/orders/{id}/cancel` (If-Match) and `GET /v1/orders/{id}/audit` (`Orders.Audit.Read`, cursor paging).
- `OrderPlacedV1` written to `orders.OutboxMessages` by a domain-event handler in the same SaveChanges as the order and its audit entry. `OrderPlacedConsumer` handles it through the inbox-backed dispatcher, confirming the order on behalf of the caller.
- Modularity: Identity.Web when `AzureAd:ClientId` is wired, else config-bound JWT bearer (`dotnet user-jwts`, tests). Also the authenticated-caller fallback policy, `RequirePermission` (Identity.Web's scope-or-app-permission requirement), Asp.Versioning with the S09 document-name resolver, OpenAPI 3.2, Scalar, ProblemDetails with `traceId`, built-in validation, JSON, per-`oid` token-bucket rate limiting, 30 s timeouts, idempotency records in `platform.IdempotencyRecords`, and the SaveChanges interceptor (domain events, then audit).
- Feature flags on Microsoft.FeatureManagement 4.8 (Microsoft schema, from appsettings until App Configuration arrives): `OrdersFeatures.ExpressCheckout` with `[FeatureFlag(Owner, RemoveBy)]` gates `POST /v1/orders/{id}/expedite` through `.RequireFeature()` (404 when off), targeting on `oid` and `groups` + `roles` via `EntraTargetingContextAccessor`, flag evaluations traced through the `Microsoft.FeatureManagement` source. On in `appsettings.Development.json`, undefined (off) elsewhere.
- `NuGet.config` with package source mapping (nuget.org only, `*` mapped to it), from the comparison with the minimal starter template. The other items from that comparison (tools manifest, Dependabot with cooldown, chiseled images, CodeQL) are in the design docs for phases 3–5.
- MigrationService applies the platform schema, then each registered module. The AppHost runs SQL Server with a data volume.
- Tests: Orders unit tests on the domain; integration tests on the in-process API against SQL Server from a SQL-only test AppHost (S08), including an authorization matrix generated from endpoint metadata and consumer tests with fabricated messages. Architecture rules 5 and 8–17 from design-testing.md.

## Design change (approved 2026-12-02)

- **`ICurrentActor`/`IActorContext` in `Starter.SharedKernel`**, the implementation (token claims) in `Starter.Modularity`. The dispatcher in `Starter.Messaging` sets the actor, and every `.Contracts` project references Messaging, so the interfaces can't live in Modularity without pulling ASP.NET Core into all contracts. Applied to design-audit.md and design-solution-layout.md.

## Choices made inside the design (no design change)

- The sample consumer handles Orders' own `OrderPlacedV1` on `orders/orders` (the design's own-subscription case). With only one module, nothing can publish `PaymentCaptured`.
- EF Core 11 generates public migration classes named `_<timestamp>_<Name>`. Rule 6 exempts `Migration`/`ModelSnapshot` types, and `.editorconfig` marks `Migrations/` as generated code, so `dotnet ef migrations add` needs no hand edits.
- Scalar tracks its latest release (3.4.1, the version S09 verified), an approved exception to the two-week rule while the template is in early development; revisit before the first release.
- A class library must call `services.AddValidation()` itself for the validation source generator to emit its metadata (documented cross-assembly registration). `AddOrders()` does.

## Deferred, with the phase that picks it up

| Item | Why not now | Phase |
|---|---|---|
| Outbox relay (`sp_getapplock` per module), Service Bus processors, emulator topology from `OrdersModule.Messaging` | The topology must be declared once for the emulator and Azure (S07), and nothing could test the relay without system tests | 3 |
| Entra auth-code + PKCE scheme in OpenAPI/Scalar | Needs the Entra Bicep outputs (S04); locally Scalar uses an HTTP bearer scheme | 3 |
| Audit grants (`DENY UPDATE, DELETE` per app identity) and their database tests | Need the managed identities' database users | 3 |
| Azure SQL in the AppHost | Azure infrastructure | 3 |
| App Configuration for flags: provider (`UseFeatureFlags()`), `UseAzureAppConfiguration()` refresh in the API, the Worker refresh loop | Azure resource | 3 |
| `dev-token.cs` wrapping `dotnet user-jwts` | Scripts phase; the generated README shows the raw commands | 4 |
| Build-time `openapi/v1.json` + drift check, event-schema snapshots (`Starter.ContractTests`) | Gated in CI | 5 |
| Idempotency and outbox housekeeping, `job <name>` mode, audit retention/erase jobs | Jobs need the Container Apps Job wiring | 6 |
| Rule 18 (meter/source names and tag allow-list), redaction tests, `enduser.id` on logs (spans have it) | With the observability work (S12) | 6 |
| Worker actor ID = its managed identity (now `IHostEnvironment.ApplicationName`) | No managed identity locally | 3 |

## Local smoke test (`aspire start`)

All resources came up healthy: SQL Server, `app-db`, the migrations (exit 0; platform then Orders), the API and the Worker. With a `dotnet user-jwts` token: place → get → expedite (flag on in Development) → cancel → audit returned 201/200s and three audit entries. `/openapi/v1.json` (OpenAPI 3.2) and `/scalar/` served. Traces show `enduser.id` and the caller type on request spans, a `FeatureEvaluation` span, and SQL spans. No warnings or errors in any resource. Fixed from what it showed:

- Readiness probes' SQL health checks exported one orphan trace per probe; the filtered request span doesn't stop its children being sampled. The health endpoints now run inside `SuppressInstrumentationScope`.
- EF Core logged every command (including two `SELECT 1` per probe) at Information. `Microsoft.EntityFrameworkCore.Database.Command` is `Warning` for the API and Worker; the MigrationService keeps the DDL.

Also learned:

- The API reads JWT bearer settings at startup, so a first `dotnet user-jwts create` (which creates the signing key) needs an API restart (`aspire resource api restart`).
- `dotnet user-jwts create` rewrites `appsettings.Development.json`, reformatting it and dropping comments. Harmless in generated repos; `dev-token.cs` (phase 4) should account for it.

## Known test gaps

- Idempotency "same key, still in progress → 409 + `Retry-After: 1`" and "handler returns 5xx → record deleted" have no test; both need a way to hold or fail a request mid-flight.
- A real `DbUpdateConcurrencyException` rollback isn't reached through the API: `CancelOrderHandler` compares the ETag before saving, so the stale path returns 412 earlier.
- `If-Match: *` and weak ETags are treated as non-matching (412). The design is silent.

## Notes for later phases

- Rule numbers differ between design-solution-layout.md (dependency rules 1–10) and design-testing.md (rules 1–19). Architecture-test comments use the former for dependency rules and the latter for the rest.

- Guid v7 doesn't sort chronologically in SQL Server's `uniqueidentifier` order. The audit endpoint pages on `(OccurredAt, Id)`. The relay must order by `OccurredAt` (plus a tiebreak) as well, not by `Id` alone.
- Audit entries record owned-collection changes as `Lines.<Property>` without a line identity.
