# Architecture tests

Find the enforced constraints by rule number. See [dependency rules](dependencies.md) for the boundaries that also require code review.

## Layer 4 — Architecture tests (`Starter.ArchitectureTests`, ArchUnitNET)

This is the one numbered list of architecture rules. The other architecture docs and the tests' failure messages use these numbers.

Structure rules (assembly/type dependencies, read from IL by ArchUnitNET):

1. Nothing references a host. Hosts reference only building blocks, `Starter.Platform`, `Starter.ServiceDefaults` and the module catalog.
2. Modules reference other modules' `.Contracts` only.
3. `.Contracts` reference only the BCL + `Starter.SharedKernel`.
4. Building blocks and `Starter.Platform` never reference modules.
5. `Domain` namespaces don't use EF Core, ASP.NET Core or Azure SDK types.
6. Module implementation types are `internal` except the module entry point.
7. `Starter.Api` doesn't reference the Service Bus SDK.

Endpoint rules (enumerate the API's `EndpointDataSource` from a test host, no database needed — plain MSTest):
8. Every endpoint except health declares a permission.
9. Every create-style `POST` requires an idempotency key.
10. Every non-GET endpoint with a route parameter named `id` (any case) or ending in `Id` requires `If-Match`.
11. Every endpoint belongs to a versioned group.
12. Every module exposes an audit read endpoint protected by an audit permission and a user role.
12a. Every user role an endpoint requires is declared in its module's `UserRoles`, is named `<Module>.<Name>`, and differs from every scope and `.All` app role.

Messaging rules:
13. Module messaging declarations compose successfully. Every concrete `IIntegrationEventHandler<T>` is declared on a subscription in its module. The subscription filter is derived from those declarations.
14. Every integration event type name ends in a version suffix (`V1`, `V2`, …) and lives in a `.Contracts` project.

Configuration, flags, audit, telemetry, registration:
15. Every `*Options` class has a validator registered with `ValidateOnStart`.
16. Every feature-flag constant has `[FeatureFlag(Owner, RemoveBy)]`, and **the build fails once a `RemoveBy` date has passed**.
17. Every aggregate root implements `IAuditable` or is marked `[NotAudited]` with justification.
18. Custom meters/activity sources are named `Starter.*`; metric tags come from an allow-list per meter.
19. Every module project is referenced by the module catalog and listed once in `ModuleCatalog.All`, and no host references a module directly (fails with the missing line).
20. Only hosts reference `Starter.Platform`, `Starter.ServiceDefaults` and the module catalog; modules use `Starter.Modularity`.
21. Every entity configuration in a module is applied by its module's DbContext.
22. Settings: a key is a host setting or a shared setting, never both; shared-settings overlays are named after an app environment; `Runtime:` keys appear only in `appsettings.Development.json` and `appsettings.Testing.json`; runtime options are registered with `AddRuntimeOptions` and read only through `IRuntimeOptions<T>`.
23. Every declared external service has a valid HTTPS origin in the AppHost's `appsettings.json` and valid job references.

The same project also runs the health-endpoint, authorization-policy, authentication-hook and route-sample checks, the [fixture startup](tests.md#fixture-startup) failure tests, the [Azure resource naming](../adr/0030-name-azure-resources-with-caf-abbreviations.md) tests and the Dev and Prod startup tests (layer 6). It references the AppHost to test `AzureNames` directly, without starting it.

Two layout rules are reviewed rather than tested: each module's DbContext uses its own schema with no cross-schema foreign keys or queries, and building blocks hold no business concepts.

API bans enforced at compile time with **Microsoft.CodeAnalysis.BannedApiAnalyzers**: `DateTime.Now/UtcNow` (use `TimeProvider`), `Task.Result`, every `Task.Wait` and `Task.WaitAll` overload, EF `UseInMemoryDatabase`, and `IsDevelopment()`/`IsProduction()`/`IsEnvironment()` outside Hosts. Logging analyzers CA1848/CA2254 as errors.
