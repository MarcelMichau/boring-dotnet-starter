# 0008. Compose modules and jobs from explicit declarations

- **Status:** Accepted
- **Date:** 2026-12-07
- **Related:** [Solution layout](../architecture/solution-layout.md), [Testing](../architecture/testing.md), [ADR 0026](0026-add-modules-with-a-generated-item-template.md)

## Context

Modules contribute endpoints, handlers, subscriptions, jobs, permissions and external services. If the hosts discovered these by scanning, missing wiring would show up only at runtime, or in Azure.

## Decision

**Modules.**
- Each module has one public entry point listed in the catalog (`ModuleCatalog.All`).
- Hosts and provisioning share its typed declarations, so missing handler, contract or job wiring fails during composition.
- Contracts stay separate from implementations, and modules communicate only across documented boundaries.

**Jobs.**
- Job definitions supply both deployment metadata and runtime registration.
- Each Container Apps Job runs the Worker image in named job mode. That mode builds only the dependencies of the selected job, so its configuration is validated on its own, and its execution result becomes the process exit code.
- The host is stopped before exit, so telemetry can flush.

**Tests.**
- Tests exercise the same registration, with in-process hosts where possible.
- The SQL fixture applies the same migrations as production.
- Cross-process tests pause delivery when they need to prove the broker routed a specific copy before a Worker consumes it.
- Stable Durable Task instance IDs plus terminal dedupe statuses prevent a second workflow after redelivery.

## Consequences

- Adding a module means one catalog line. The architecture tests fail until it's there.
- No assembly scanning: everything a module provides is visible from its entry point.
