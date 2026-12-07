# Test real composition and contracts

Architecture tests require the assembly loader to discover projects before checking dependency rules, so an empty input cannot make the suite pass. Rules inspect dependency targets directly because forbidden framework types live outside the solution assemblies. EF Core’s generated migrations may be public so scaffolding remains usable. Module entities are registered explicitly so tests can catch any missing mapping without assembly scanning.

The API tests mint signed JWTs and drive the real bearer handler. Each host uses its own project as content root, preventing common appsettings filenames from colliding in the test output. SQL permission tests disable pooling for impersonated sessions, which cannot be reset for reuse. Database fixtures migrate once, and system tests run against disposable resources with fresh storage.

Contract tests treat removed or retyped properties and newly required properties as breaking. OpenAPI and event schema snapshots use stable JSON formatting so file diffs show contract changes. Runtime metric tests allow only tags with bounded value sets to keep cardinality under control.

See [testing design](../design/design-testing.md).
