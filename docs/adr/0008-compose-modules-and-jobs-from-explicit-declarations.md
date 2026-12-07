# Compose modules and jobs from explicit declarations

Each module has one public entry point in the catalog. Hosts and provisioning share its typed declarations, so missing handler, contract, or job wiring can fail during composition. Contracts stay separate from implementations, and modules can only communicate across documented boundaries.

Job definitions supply both deployment metadata and runtime registration. Each Container Apps Job runs the Worker image in named job mode. That mode builds only the dependencies of the selected job, so its configuration is validated independently and its execution result becomes the process exit code. The host is stopped before exit so telemetry can flush.

Tests exercise the same registration with in-process hosts where possible. The SQL fixture applies the same migrations as production. Cross-process tests pause delivery when they need to prove the broker routed a specific copy before a Worker consumes it. Stable Durable Task instance IDs plus terminal deduplication statuses prevent starting a second workflow after redelivery.

See [solution layout](../design/design-solution-layout.md) and [testing design](../design/design-testing.md).
