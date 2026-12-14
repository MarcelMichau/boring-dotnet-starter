# Data ownership and persistence

An Orders request can update the order, record its audit history and queue a message atomically because these writes share a schema and transaction. Other modules learn about the change through [integration events](reliable-messaging.md).

See [database migrations in Azure](../reference/deployment.md#database-migrations-in-azure) for the deployment sequence.

## Data

- One Azure SQL database, one schema per module. A module can move to its own database later because nothing crosses schemas.
- Outbox, inbox and audit tables live in each module's schema, so the business change, outgoing events and audit entries commit in one transaction.
- `platform` schema (owned by `Starter.Platform`) holds cross-cutting infrastructure tables: idempotency records.
- Migrations live in the module; `Starter.MigrationService` runs them all. Locally the API waits for it to finish (`WaitForCompletion`); in Azure it runs as a manual Container Apps Job, started by the AppHost's `run-migrations` pipeline step before the apps roll out (`Infrastructure/Migrations.cs`, [ADR 0014](../adr/0014-run-migrations-as-a-job-before-rollout.md)).
