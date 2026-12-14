# Alerts and dashboards

Use the alert name to find the corresponding procedure in your generated solution’s `docs/runbooks.md`.

## Synthetic monitoring

- Application Insights availability tests need a public endpoint; prod's API is internal-only.
- The **`smoke-test` Container Apps Job also runs on a schedule** (every 5 minutes) inside each environment: `/health/ready` + 401-without-token. A failed execution raises an alert. It calls the API by its in-environment name and skips the 401 check when there's no module ([Environments](../concepts/azure.md), [ADR 0025](../adr/0025-run-smoke-tests-as-one-scheduled-job.md)).

## Alerts (as code, `Infrastructure/Observability.cs` + Bicep)

Alerts, action groups, diagnostic settings and the dashboard are Bicep templates under `Infrastructure/Bicep/` (`monitoring.bicep`, `dashboard.bicep`), referenced by the AppHost (Azure.Provisioning.Monitor is beta). Signals ([ADR 0021](../adr/0021-entra-only-telemetry-ingestion-with-unsampled-logs.md)):

- **Metric alerts**: Service Bus `DeadletteredMessages` by `EntityName` (#5); SQL `cpu_percent` / `log_write_percent` (#8).
- **Log alerts** (`scheduledQueryRules`): the environment's `ContainerAppSystemLogs_CL` for job failures (reason `BackoffLimitExceeded` or `DeadlineExceeded`, by job: #1, #6) and crash loops (non-zero `ContainerTerminated`, by app: #7); `customMetrics` for OpenTelemetry metrics (#4, #10); `requests` (#2, #3); the workspace's `Usage` table (#9).
- #1, #6 and #7 are log alerts because Container Apps Jobs don't support multi-resource metric alerts, and the alerts deploy before the compute they would scope. The log alerts skip query validation, because a new workspace has no Container Apps tables yet.
- Dashboard replica panels use the `Replicas` metric's Average (its primary aggregation, Maximum, under-reports; [ADR 0019](../adr/0019-scale-the-worker-with-keda-and-managed-identity.md)).

| # | Signal | Condition | Severity prod / dev |
| --- | --- | --- | --- |
| 1 | Scheduled smoke test | Any failed execution | Sev1 / Sev3 |
| 2 | API server errors | 5xx > 1% of requests over 5 min | Sev2 / Sev3 |
| 3 | API latency | p95 > 1s over 15 min | Sev3 / — |
| 4 | Outbox stuck | `oldest_pending_age` > 120s for 5 min | Sev2 / Sev3 |
| 5 | Dead letters | Dead-lettered messages > 0 on any subscription | Sev2 / Sev3 |
| 6 | Job failures | Failed execution of any scheduled job or migration job | Sev2 / Sev3 |
| 7 | Crash loops | Container Apps replica restarts > 3 in 15 min | Sev2 / Sev3 |
| 8 | SQL pressure | CPU or log IO > 80% for 15 min | Sev3 / — |
| 9 | Ingestion volume | Daily Log Analytics ingestion above threshold | Sev3 / Sev3 |
| 10 | Runtime setting rejected | `starter.runtime_settings.rejected` > 0 (an App Configuration edit failed validation; the app kept the last valid value) | Sev3 / Sev3 |

- Thresholds are fixed in `monitoring.bicep`, except the ingestion threshold (`Parameters__ingestion_alert_mb`, default dev 800 MB, prod 5000 MB). #3 and #8 are prod only.
- Action groups: recipients from `Parameters__alert_emails` in both environments, plus a webhook from `Parameters__alert_webhook` in prod.
- Each alert description links to `docs/runbooks.md#<alert>`; the template ships a short runbook per alert.

## Dashboards (Azure Monitor dashboards with Grafana, as code)

- **Built-in**: Application Insights experiences and the Azure-managed Grafana dashboards for Application Insights and Container Apps — free, in the portal.
- **"Starter overview" dashboard**, Grafana JSON model committed under `src/Hosts/Starter.AppHost/Infrastructure/Dashboards/`, deployed per environment by the AppHost as an Azure resource:
  - API: request rate, error rate, p50/p95 latency per endpoint group and version.
  - Messaging per module: outbox pending + oldest age, relayed, handled by outcome, handle duration; DLQ counts per subscription.
  - Jobs: executions and failures per job; smoke-test status.
  - Feature flags: evaluations by flag and result.
  - Platform: API and Worker replicas, SQL CPU.
- Panels query Application Insights / Log Analytics / Azure Monitor metrics only.
