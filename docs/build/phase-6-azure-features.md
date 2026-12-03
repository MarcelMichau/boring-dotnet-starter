# Phase 6 — Workflows, jobs, observability, KEDA and zone redundancy

- **Date**: 2026-12-03
- **Done means**:
  - spikes S10, S11, S12, S13 and S15 are recorded, with approved design changes applied, and S19 is skipped;
  - the Durable Task Scheduler runs locally and has Azure infrastructure, with a sample workflow;
  - the jobs exist and are tested at every layer;
  - telemetry is Entra-only, with `enduser.id` on logs, redaction and rule 18;
  - alerts, the action group, diagnostic settings and the dashboard are code;
  - the Worker has KEDA rules;
  - PSRule passes without the temporary monitoring suppressions;
  - `eng/verify-template.sh` passes for every switch combination.

## Spikes

| Spike | Outcome | Design changes (approved 2026-12-03) |
| --- | --- | --- |
| [S10](../spikes/results/S10-keda-service-bus.md) KEDA | Pass: identity-based `azure-servicebus` rules scaled 1 → 5 → 1 | None |
| [S11](../spikes/results/S11-zone-redundancy.md) Zone redundancy | Pass for the environment, SQL, Service Bus Premium and Redis; DTS Dedicated reported no zone redundancy in `southafricanorth` | Prod DTS defaults to Consumption |
| [S12](../spikes/results/S12-app-insights-entra.md) Entra-only App Insights | Pass with an SDK bug: the exporter drops logs inside spans on .NET 11 | `EnableTraceBasedLogsSampler = false`; `enduser.id` on logs is a custom dimension; monitoring as Bicep |
| [S13](../spikes/results/S13-durable-task-scheduler.md) Durable Task Scheduler | Pass: emulator, managed identity, private endpoint on Consumption | Private endpoint; Data Contributor; dedupe statuses; our own Bicep |
| [S15](../spikes/results/S15-grafana-dashboards.md) Grafana dashboard | Pass: `Microsoft.Dashboard/dashboards` from a committed model | None |
| S19 ARM Private Link | Skipped (user's decision): it needs a tenant-wide management-group association | Difference #3 stays |

The S11 and S12 spike groups (`rg-spike-11`, `rg-spike-12`) are deleted. A subscription query afterwards confirmed both are gone. The `Microsoft.DurableTask` and `Microsoft.Dashboard` providers stay registered.

## What landed

### Observability (S12, S15)
- **Service defaults:**
  - `UseAzureMonitor` uses the app's user-assigned identity (`AZURE_CLIENT_ID`) and `EnableTraceBasedLogsSampler = false`;
  - redaction (`AddRedaction` with the erasing fallback redactor, `EnableRedaction`);
  - `Azure.Identity` logs at Warning in every host.
- **AppHost (`Observability.cs`):**
  - Application Insights has local auth off;
  - `WithTelemetryPublisher(identity)` gives each app and job Monitoring Metrics Publisher (gap filled: Aspire has no role-assignment API for Application Insights).
- **Audit logs (`AuditLogs.cs`):** a minimal `Microsoft.Insights/diagnosticSettings` provisioning type puts the audit setting in each resource's own module, for Key Vault (`audit`), App Configuration (`Audit`) and Service Bus (`audit`). Gap filled: Azure.Provisioning.Monitor is beta and can't scope a setting to a resource, and PSRule only links settings declared next to the resource.
- **`Bicep/monitoring.bicep`:**
  - SQL auditing to Log Analytics;
  - the action group (`Parameters__alert_emails`, plus `Parameters__alert_webhook` in prod);
  - alerts #1–#10, using the signals from S12 (table below).
- **`Bicep/dashboard.bicep` with `Dashboards/overview.json`:** 20 panels across API, messaging, jobs, flags and platform. Resource IDs are placeholders replaced at deploy time.
- **Outbox gauges.** The outbox relay reports `starter.outbox.pending` and `starter.outbox.oldest_pending_age` per module, measured every 15 seconds by the lock holder.
- **Caller identity on logs.**
  - The API's `UseCallerTelemetry` puts `enduser.id`, caller type and client app on the request span and in a log scope.
  - The dispatcher adds `enduser.id` as a log scope.

| Alert | Signal |
| --- | --- |
| #1 smoke test, #6 jobs | `ContainerAppSystemLogs_CL` reason `BackoffLimitExceeded`/`DeadlineExceeded` by job (log alert) |
| #2 server errors, #3 latency (prod) | `requests` in Application Insights |
| #4 outbox stuck, #10 runtime setting rejected | `customMetrics` |
| #5 dead letters | `DeadletteredMessages` by `EntityName` (metric alert) |
| #7 crash loop | `ContainerAppSystemLogs_CL` non-zero `ContainerTerminated` by app |
| #8 SQL pressure (prod) | `cpu_percent`, `log_write_percent` (metric alerts) |
| #9 ingestion | `Usage` above `Parameters__ingestion_alert_mb` (dev 800, prod 5000) |

Jobs and apps can't be metric-alert scopes from the same deploy: Container Apps Jobs don't support multi-resource metric alerts, and the alerts deploy before the compute. So #1, #6 and #7 are log alerts over the environment's system logs. The log alerts skip query validation, because a new workspace has no Container Apps tables yet.

### Workflows (S13, `--workflows`)
- **AppHost (`Workflows.cs`):**
  - locally, Aspire's Durable Task Scheduler emulator and task hub `workflows` (experimental `ASPIREDURABLETASK001`);
  - in Azure, `Bicep/workflows.bicep`:
    - the scheduler (Consumption, or Dedicated via `Parameters__dts_capacity_units`), with public access off;
    - the task hub;
    - Durable Task Data Contributor for the Worker identity;
    - the private endpoint, DNS zone and VNet link.
  - The Worker gets `ConnectionStrings__workflows` with `Authentication=ManagedIdentity;ClientID=<worker identity>`.
- **Worker:** `AddWorkflows(registry => registry.AddOrdersWorkflows())` hosts the worker and client.
- **Orders:**
  - `FulfilOrderOrchestration` ships a confirmed order through `ShipOrderActivity`, retried while the confirmation isn't yet visible, and audited on behalf of the customer;
  - `StartFulfilmentWhenConfirmed`, a handler for the `OrderConfirmed` domain event, starts it with `fulfil-order-{id}` and dedupe statuses;
  - there's a new `Shipped` status, a string column with no migration.

  It uses a domain event, not a change to the consumer, so the consumer compiles the same with and without `--workflows`.

### Jobs
- **`Starter.Modularity.Jobs`:** `IJob`, `JobDescription(Name, Schedule, Access)`, `AddJob<T>(name)`, and `PlatformJobs`:
  - `housekeeping`: daily, sent outbox rows older than 7 days and expired idempotency keys;
  - `audit-retention`: daily;
  - `audit-erase`: by hand;
  - `dlq-replay`: by hand.

  Modules add theirs (`OrdersModule.Jobs`: `orders-expire-unpaid`, hourly).
- **Worker job host.** It registers only the named job, so a job validates only its own settings. It maps `--subscription`, `--subject`, `--since`, `--max`, `--dry-run` and `--actor` onto settings, and sets the actor to the job name (`System`).
- **Maintenance code.**
  - `AuditMaintenance` (retention, erasure), `OutboxCleanup` and `IdempotencyCleanup` work on every module's conventional tables, found by name.
  - `DeadLetterReplay` sends copies with `ReplayTo` and `OriginalMessageId`, then completes the dead letters. Messages that don't match stay where they are.
- **Database roles (`AppRuntimeRole`).**
  - `audit_retention` (SELECT, DELETE on audit tables) and `audit_erase` (SELECT and UPDATE on the actor columns only) join `app_runtime`.
  - Each identity is in exactly one role, because `app_runtime`'s DENY would override a grant. `EnsureMembersAsync` moves a user between roles.
- **AppHost (`Jobs.cs`).** One Container Apps Job per job: its own identity, App Configuration reader, shared-settings snapshot, telemetry, and only the access its description asks for. Each runs for at most 30 minutes, with no retries. The migration job creates every app and job database user in its role.

### Scaling and zones (S10, S11)
- **KEDA.** The Worker gets one `azure-servicebus` rule per subscription in `Modules.Messaging`, using its identity, with `messageCount` from the profile (10, `Parameters__messages_per_replica`).
- **Zone redundancy needs no change.** S11 confirmed the existing settings.

### Scripts
`bootstrap.cs` registers the resource providers the AppHost's resources need, read from `aspire publish`: 16, including `Microsoft.DurableTask` and `Microsoft.Dashboard`. The deploy identity is Contributor on its resource group only, so it can't register them, and a fresh subscription's first deploy would fail. The role list now has 9 roles, adding Monitoring Metrics Publisher and Durable Task Data Contributor.

### Tests
- **Unit:** `Order.Ship`, and redaction of a `[PersonalData]` property.
- **Integration** (69, up from 55):
  - database tests for each job role (allowed work, denied everything else);
  - retention, erasure and housekeeping;
  - the expire job as the job's actor;
  - the workflow started from the consumer (a recording `DurableTaskClient`);
  - `enduser.id` scopes on API and consumer logs.
- **System** (8, up from 4):
  - the workflow ships an order on the emulator;
  - a dead-lettered message is replayed by `dlq-replay` and handled once;
  - `housekeeping` and `audit-retention` exit 0.
- **Architecture:**
  - rule 15 covers every job's host;
  - every job host passes startup validation with Dev and Prod settings;
  - rule 18 (names) checks `Starter.*` sources and meters and `starter.*` instruments.
- **Rule 18 (tags)** runs during the whole integration assembly: `MetricTagRecorder` fails the run on a tag outside the allow-list (`module`, `subject`, `outcome`, `options.type`).

### Documentation (generated repository)
- `docs/runbooks.md`: one section per alert, plus erasure and dead-letter replay procedures.
- `docs/data-handling.md`: where personal data goes, its retention and its removal.
- The README covers jobs, workflows, monitoring and the optional parameters.

## Choices inside the design
- **Housekeeping.** One `housekeeping` job does the outbox cleanup and the idempotency housekeeping: two daily deletes of expired rows with the same identity and role.
- **The inbox isn't cleaned.** A replay keeps its original ID, so deleting old inbox rows would let a late replay be handled twice. Its growth is one small row per handled message.
- **`Orders:ExpireUnpaidAfter` (default 1 day) stays a code default.** Only the job reads it, so it isn't in the shared settings files until a host needs it there.
- **`orders-expire-unpaid`.** In the sample, "unpaid" means never confirmed: confirmation is the sample's payment.
- **Manual job arguments.** In Azure they are given as `Key=Value` (`DeadLetterReplay:Subscription=...`), because `--subscription` would be read by the Azure CLI.

## Findings
- **Exporter bug.** Azure.Monitor.OpenTelemetry.Exporter 1.10.0 drops every log inside a sampled span on .NET 11 (Azure/azure-sdk-for-net#65038). Disabling the trace-based log sampler fixes it.
- **Durable Task Worker role** can't schedule orchestrations; Data Contributor can.
- **A deterministic instance ID alone restarts a completed orchestration;** dedupe statuses refuse it.
- **Aspire writes `int` Bicep parameters as `''`,** so the templates take strings and convert them.
- **The Container Apps `Replicas` metric's Maximum under-reports;** Average is right.
- **Bicep types.** Bicep 0.46 has no types for `Microsoft.Dashboard` 2026-09-01 (BCP081 warning). The GA version deploys.
- **Logging in tests.** The `Testing` environment's Warning default hides Information logs from a fake logger unless it has its own filter.

## Verification
- `eng/verify-template.sh` passed all six cases on a disk-backed work folder:
  - zero warnings and zero errors in every case;
  - tests: 156 in the default, no-CI and skip-restore cases; 152 with `--workflows false`; 67 with no sample module, including minimal;
  - scripts built and `--what-if` passed: 9 roles, or 8 without workflows.

  The first run caught the integration tests' `RecordingWorkflowClient` left in the `--workflows false` output; it's now excluded.
- `eng/negative-checks.sh`: the new checks 17 (a meter outside `Starter.*`) and 18 (a high-cardinality tag on `starter.outbox.relayed`) fail as they should, and the tree is restored.
- PSRule (local, published output): dev 678 rules, prod 707 rules, 0 failures. The temporary `Starter.Phase6.Monitoring` suppression group is removed.
- `bootstrap.cs --what-if`: 9 roles and 16 resource providers.

## Deferred

| Work | Dependency |
| --- | --- |
| The template's own deploy: alerts firing, the dashboard rendering in the portal, KEDA and DTS behind the private endpoint, jobs on schedule | Phase 8 end-to-end run |
| `az containerapp job start --image ... --args job <name> Key=Value` for `audit-erase` and `dlq-replay` in Azure | Phase 8 |
| Exporter 1.11 stable: keep `EnableTraceBasedLogsSampler = false` (logs aren't sampled by design), but recheck the bug | When it ships |
| `boring-module` adds a module's jobs and workflows lines | Phase 7 |
