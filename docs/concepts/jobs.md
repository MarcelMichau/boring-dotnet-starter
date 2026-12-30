# Background jobs

The Worker normally stays running. In job mode the same executable runs one task and exits. Jobs can run on a schedule or on demand from the Aspire dashboard.

## Job registration

- **Jobs**: the AppHost declares one Container Apps Job per job, all from the Worker project — `PublishAsScheduledAzureContainerAppJob` for cron jobs (cron in UTC), `PublishAsAzureContainerAppJob` (manual trigger) for `dlq-replay` and `audit-erase`. `smoke-test` is one scheduled job that `aspire deploy` also starts after each rollout ([ADR 0025](../adr/0025-run-smoke-tests-as-one-scheduled-job.md)).
  - Each module declares its jobs in `IModule.Jobs`. `JobDescription.For<TJob>` binds a job's name, schedule and access to its implementation and the services it needs at startup.
  - The AppHost and the Worker compose the same list, platform jobs included, and reject duplicate names before provisioning or running a job. Started as `job <name>`, the Worker registers only that job's dependencies.
  - The migration job isn't one of these: it runs the MigrationService project and gates the deploy (see [data ownership](data.md)).
