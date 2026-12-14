# 0014. Run migrations as a job from a deploy pipeline step

- **Status:** Accepted
- **Date:** 2026-12-02
- **Related:** [Environments: database migrations](../reference/deployment.md#database-migrations-in-azure), [Solution layout](../reference/solution-structure.md), [ADR 0003](0003-separate-azure-provisioning-from-runtime-access.md)

## Context

New API and Worker revisions must not receive traffic until the schema they expect exists, and a failed migration must stop the rollout. SQL is private, so the GitHub runner has no line of sight to it.

## Decision

- The MigrationService is published as a manual-trigger Container Apps Job with `ReplicaRetryLimit = 0` and an explicit `ReplicaTimeout`.
- A custom pipeline step, `run-migrations`, in `Infrastructure/Migrations.cs` depends on `provision-<migrations>-containerapp` and is required by every `provision-<api|worker>-containerapp`. It starts a job execution through ARM, polls it, and fails the deploy if the execution ends `Failed`, `Stopped` or `Degraded`.
- Locally the API keeps `WaitForCompletion(migrations)`.
- Migrations stay backward compatible (expand, then contract).

## Alternatives considered

The options were tried in this order:

1. **`WaitForCompletion` honoured by `aspire deploy`.** It isn't: `aspire deploy` deploys a manual job but never runs it.
2. **A custom pipeline step.** Chosen.
3. **A workflow step** that starts the job with `az containerapp job start` and waits, before a second `aspire deploy` phase. Not needed.
4. **An EF Core migration bundle run by the workflow.** Rejected because it needs network access to private SQL.

## Consequences

- The job definition is updated even when the migration fails, so after a failed deploy the job holds the new image while the apps stay on the old one. The next successful deploy overwrites it. Nothing runs a manual job by accident.
- A failed deploy can leave a non-atomic migration partly applied. EF Core runs each migration in a transaction where SQL Server allows it, and backward-compatible migrations keep the old revision working.
- `aspire deploy --list-steps` rejects the custom step, because per-resource steps exist only after `before-start`. A real deploy validates it correctly.
- Aspire now supports EF migration bundles, but its deployment guidance still uses a custom step that runs a manual Container Apps job to gate rollout (checked 2026-12-12). The migration runner also orders the platform schema first and manages SQL role membership.
- Teardown must delete the apps and jobs before the environment. A direct environment delete is refused with `ManagedEnvironmentHasContainerApps` while any remain.

## Evidence

Spike S05 (2026-12-02), on Aspire 17.0.0. Three deploys were run: v1, v2 and a deliberately failing v3. Each pipeline timeline showed the job's provisioning, then `run-migrations`, then the API's container app. For v3 the job failed, `aspire deploy` stopped with `Step 'run-migrations' failed`, no API revision was created, and v2 kept 100% of the traffic.

The spike code was in `spikes/S05-migrations` and `.github/workflows/spike-05-migrations.yml` up to commit `2129602`.
