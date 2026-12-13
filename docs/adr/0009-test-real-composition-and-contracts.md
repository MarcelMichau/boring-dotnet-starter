# 0009. Test real composition and contracts

- **Status:** Accepted
- **Date:** 2026-12-07
- **Related:** [Testing](../architecture/testing.md), [ADR 0016](0016-test-messaging-against-the-service-bus-emulator.md), [ADR 0017](0017-share-one-sql-container-per-test-assembly.md)

## Context

Tests should fail for the reasons production would: the real bearer handler, real SQL, the real module composition and the published contracts. Doubles are kept for what is truly external.

## Decision

**Architecture tests.**
- The assembly loader must discover projects before dependency rules are checked, so an empty input can't make the suite pass.
- Rules inspect dependency targets directly, because forbidden framework types live outside the solution's assemblies.
- EF Core's generated migrations may be public, so scaffolding stays usable.
- Module entities are registered explicitly, so tests can catch a missing mapping without assembly scanning.

**API and database tests.**
- API tests mint signed JWTs and drive the real bearer handler.
- Each host uses its own project as content root, so common `appsettings` file names can't collide in the test output.
- SQL permission tests disable pooling for impersonated sessions, which can't be reset for reuse.
- Database fixtures migrate once. System tests run against disposable resources with fresh storage.

**Contract tests.**
- Removed or retyped properties, and newly required properties, are breaking.
- OpenAPI and event schema snapshots use stable JSON formatting, so file diffs show contract changes.
- Runtime metric tests allow only tags with bounded value sets, which keeps cardinality under control.

## Consequences

- No mocking library and no EF in-memory provider. Fakes are hand-written, and time and logging use Microsoft's `FakeTimeProvider` and `FakeLogger`.
- Contract drift fails CI rather than surprising consumers.
