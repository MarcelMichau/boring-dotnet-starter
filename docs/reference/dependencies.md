# Dependency rules

Check these rules when adding a project reference. The [module catalogue](../concepts/modules.md) lets hosts discover implementations without referencing each one directly.

## Dependency rules

The numbers are the architecture-test rule numbers in [Testing](architecture-tests.md#layer-4--architecture-tests-starterarchitecturetests-archunitnet), which also lists the endpoint, messaging and configuration rules.

- **Rule 1.** Nothing references a host. Hosts reference building blocks, `Starter.Platform`, `Starter.ServiceDefaults` and the module catalog, and reach modules only through the catalog.
- **Rule 2.** A module may reference another module's `.Contracts` only — never its implementation project.
- **Rule 3.** `.Contracts` projects reference only the BCL and `Starter.SharedKernel` (for `IIntegrationEvent`). They are the stable, versioned public API of a module, and consuming them never pulls in Service Bus, EF Core or ASP.NET Core.
- **Rule 4.** Building blocks and `Starter.Platform` never reference modules (and, by rule 20, not the module catalog either).
- **Rule 5.** A module's `Domain` namespace may not use EF Core, ASP.NET Core, or Azure SDK types.
- **Rule 6.** Module implementation types are `internal`; only the module entry point (`OrdersModule`) is public. Tests use `InternalsVisibleTo`.
- **Rule 7.** `Starter.Api` does not reference the Azure Service Bus SDK.
- **Rule 19.** Every module is listed once in `ModuleCatalog.All`, and no host references a module project directly (explicit registration safety net).
- **Rule 20.** Only hosts reference `Starter.Platform`, `Starter.ServiceDefaults` and the module catalog; modules use `Starter.Modularity`.

Reviewed, not tested:

- Each module's DbContext uses its own SQL schema. No cross-schema foreign keys or queries.
- Building blocks contain no business concepts (rule of thumb: if two modules disagree about it, it doesn't belong there).
