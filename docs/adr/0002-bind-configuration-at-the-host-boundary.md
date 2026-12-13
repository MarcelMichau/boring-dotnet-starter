# 0002. Bind configuration at the host boundary

- **Status:** Accepted
- **Date:** 2026-12-07
- **Related:** [Configuration](../architecture/configuration.md)

## Context

Settings come from several places: each host's `appsettings*`, settings shared by every app and job, operator-owned feature flags and runtime settings in Azure App Configuration, and secrets in Key Vault. A rollback must restore the settings a revision was deployed with, and a bad operator edit must not take an app down.

## Decision

**Shared settings.** The AppHost flattens shared settings into environment variables on every app and job revision, so a rollback restores the settings that went with it. Tests load the same settings through the same helper.

**Operator-owned values.** Azure App Configuration supplies feature flags and runtime settings. Hosts that need the store fail startup when it's unavailable. The API refreshes on requests. The Worker has no HTTP middleware, so it polls.

**Validation.**
- Initial values must pass startup validation, and later edits are applied only after validation.
- The normal `BindConfiguration` path can throw in the reload callback. The runtime wrapper therefore owns notifications, deduplicates unchanged section values, and keeps the last valid object when an edit is rejected.
- Binding runs at the concrete call site, so the source generator can see the actual type.
- Each operation reads a setting once.

**Feature flags.**
- Flags carry an owner and a removal date, because the library has no lifecycle check.
- Endpoint gating uses a per-request snapshot and returns 404 for a disabled flag, consistent with MVC's default handler.
- Entra targeting combines the caller's object ID, group IDs and app roles, so flags can target service callers.

## Consequences

- Shared settings change only with a deploy, and they roll back with the revision.
- Runtime settings aren't rolled back with revisions. An invalid edit keeps the last valid value and raises an alert.
- The build fails once a flag passes its removal date.
