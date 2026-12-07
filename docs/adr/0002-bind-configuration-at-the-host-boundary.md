# Bind configuration at the host boundary

AppHost flattens shared settings into every application and job revision so a rollback restores the associated settings. Tests load the same settings through the same helper. Azure App Configuration supplies operator-owned flags and runtime settings. Hosts that need the store fail startup when it is unavailable. The API refreshes on requests and the Worker polls because it has no HTTP middleware.

Initial values must pass startup validation. Later edits are applied only after validation. The normal BindConfiguration path can throw in the reload callback, so the runtime wrapper owns notifications, deduplicates unchanged section values, and retains the last valid object on rejection. Binding runs at the concrete call site so the source generator can see the actual type. Each operation reads the setting once.

Feature flags carry an owner and removal date because the library has no lifecycle check. Endpoint gating uses a request snapshot and returns 404 for a disabled flag, consistent with MVC’s default handler. Entra targeting combines the caller’s object ID, group IDs, and app roles so flags can target service callers.

See [configuration design](../design/design-configuration.md) and [Phase 7b](../build/phase-7b-simplifications.md).
