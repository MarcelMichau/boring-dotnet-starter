# S05 — Migrations complete before new revisions go live

- **Date**: 2026-12-02
- **Outcome**: pass with option 2, a custom `aspire deploy` pipeline step. Option 1 (`WaitForCompletion`) doesn't apply to deployments.
- **Versions**: Aspire CLI and hosting 17.0.0, `Azure.ResourceManager.AppContainers` 1.6.0, .NET SDK 11.0.100.

## What was tested

The [AppHost](../../../spikes/S05-migrations/AppHost/Program.cs) has an Azure SQL database, a [migration service](../../../spikes/S05-migrations/Migrations/Program.cs) published as a manual Container Apps Job, and an [API](../../../spikes/S05-migrations/Api/Program.cs). The API refuses to start unless the schema version matches its build. The migration takes 45 seconds, so the ordering is visible. `SpikeSchemaVersion` and `SpikeFailMigration` simulate shipping a new migration and shipping a broken one.

The custom step `run-migrations` (`builder.Pipeline.AddStep`) depends on `provision-<migrations>-containerapp` and is required by `provision-<api>-containerapp`. It starts a job execution through ARM (`ContainerAppJobResource.StartAsync`), polls it every 10 seconds, and throws if the execution ends `Failed`, `Stopped` or `Degraded`. The [workflow](../../../.github/workflows/spike-05-migrations.yml) deployed v1, then v2, then a failing v3, as a deploy identity with the bootstrap's derived RBAC condition. [verify.sh](../../../spikes/S05-migrations/verify.sh) compared job executions with API revisions.

## Evidence

| Run | Migration execution | API revision | Result |
| --- | --- | --- | --- |
| [v1](https://github.com/MarcelMichau/boring-dotnet-starter/actions/runs/46877160041) (first deploy, 7m 58s) | `igcth42` 12:09:34 → 12:10:45, Succeeded | `ra9ym5p` created 12:11:04 | API `{"expectedVersion":1,"schemaVersion":1}` |
| [v2](https://github.com/MarcelMichau/boring-dotnet-starter/actions/runs/46878740640) (3m 56s) | `8azrxx7` 12:15:05 → 12:16:13, Succeeded | `0000001` created 12:16:37, 100% traffic | API `{"expectedVersion":2,"schemaVersion":2}` |
| [v3, failing](https://github.com/MarcelMichau/boring-dotnet-starter/actions/runs/46879590131) | `l0067ip` started 12:20:09, Failed | None created; `0000001` (v2) keeps 100% traffic | `aspire deploy` failed: `Step 'run-migrations' failed: Migration job execution s05-dev-migrations-l0067ip ended with status Failed; the rollout stops here.` The API still serves v2. |

The pipeline timeline in each successful run shows the order: `provision-…-migrations-containerapp` → `run-migrations` → `provision-…-api-containerapp`. In v1, the job was provisioned at 12:09:31, `run-migrations` ran from 12:09:34 to 12:10:49, and the API's container app deployment started at 12:10:49.

## Surprises / differences from the design docs

- **`WaitForCompletion` is local-run only.** `aspire deploy` deploys a manual job but never runs it. Adding `WaitForCompletion` didn't change the deploy plan. Aspire's EF docs say the same about `RunDatabaseUpdateOnStart`. The AppHost keeps `WaitForCompletion` for `aspire run`.
- **`aspire deploy --list-steps` rejects the custom step** with `depends on unknown step 'provision-s05-dev-migrations-containerapp'`. Per-resource compute steps only exist after `before-start`, which a real deploy runs and `--list-steps` doesn't. The docs describe this deferred validation, but the listing command doesn't honour it. Step names follow `provision-<resource>-containerapp` for apps and jobs alike.
- **The job definition is updated even when the migration fails.** After v3, the job holds the v3 image and settings while the API stays on v2. The next successful deploy overwrites it, and the job is manual, so nothing runs it by accident.
- **A failed deploy can leave the schema partly migrated** if a migration isn't atomic. EF Core runs each migration in a transaction where SQL Server allows, and the design already requires backward-compatible (expand/contract) migrations. Both still matter.
- **The step uses `AzureCliCredential`**, which matches how CI and the bootstrap sign in. The template should use the same credential source Aspire uses for provisioning, so local `aspire deploy` behaves the same.
- **Teardown:** a direct environment delete is refused with `ManagedEnvironmentHasContainerApps` while apps or jobs remain. `teardown.cs` must delete the apps and jobs first, then the environment, then the resource group.
- **The design's open question is settled.** "Must finish before new API/Worker revisions go live" is achievable inside `aspire deploy`, with no second workflow phase and no line of sight to SQL from the runner.

## Proposed design changes (needs user approval)

**All three approved (2026-12-02)** and applied to `design-environments.md` (migrations section, AppHost layout), `design-solution-layout.md`, `design-template.md` (teardown order) and `decisions.md`.

1. In `design-environments.md`, "Database migrations in Azure": the MigrationService is a manual Container Apps Job. A custom pipeline step, `run-migrations`, starts it after `provision-<migrations>-containerapp` and before every `provision-<api|worker>-containerapp`. The step fails the deploy, and with it the rollout, if the execution doesn't succeed. Locally the API keeps `WaitForCompletion(migrations)`.
2. In `design-solution-layout.md`, `Starter.AppHost` gains `Infrastructure/Migrations.cs`, holding the job definition and the pipeline step. `ReplicaRetryLimit` is 0, so a bad migration isn't retried blindly, and `ReplicaTimeout` is set explicitly.
3. Extend the `teardown.cs` order from S02: delete apps and jobs, then the environment, then the resource group.

## Cleanup done

Deleted `rg-spike-05`. The direct environment delete at 12:22 was refused while apps remained. After resource group deletion removed the apps, the environment sat in `ScheduledForDelete` through a direct delete at 12:23 and only went after a second direct delete at 12:37. A subscription query at 12:49 UTC confirmed that no `rg-spike-*` group remains. Removed `AZURE_CLIENT_ID` from the `spike-05-dev` GitHub environment.
