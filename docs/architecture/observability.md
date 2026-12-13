# Observability

Scope: what the apps emit (traces, metrics, logs), where it goes, how it's correlated, what's alerted on, dashboards, and cost controls. The business audit trail is a separate concern — see [Audit](audit.md).

## Key decisions
- **Prod trace sampling**: the Azure Monitor Distro default (rate-limited, ~5 traces/s per instance). Dev samples 100%.
- **User identity in telemetry**: record the user's Entra object ID (`oid`) as `enduser.id` on spans and logs, alongside caller type and client app ID.
- **Business audit trail**: built in from the start — designed in [Audit](audit.md) (telemetry is sampled and expires, so it is not the audit log).
- **Template dashboard**: Azure Monitor dashboards with Grafana, deployed as code from the AppHost.

## Principles
- **OpenTelemetry everywhere, one backend per environment.** Locally: the Aspire dashboard (OTLP). Azure: Application Insights + Log Analytics via the **Azure Monitor OpenTelemetry Distro** (Microsoft's supported path, includes Entra auth, offline retry, standard metrics).
- **Instrument with .NET's built-in APIs** (`ActivitySource`, `Meter`, `ILogger`) — no vendor SDK calls in module code.
- **Everything as code**: alert rules, action groups, dashboards are deployed by the AppHost; nothing created by hand in the portal.
- **Every alert is actionable** and links to a runbook section.

## Wiring (Starter.ServiceDefaults)
- `AddServiceDefaults()` configures OpenTelemetry logging, metrics and tracing with OTLP export (Aspire dashboard locally).
- In Azure (`APPLICATIONINSIGHTS_CONNECTION_STRING` present, injected by the AppHost from an `AddAzureApplicationInsights` resource): `.UseAzureMonitor(o => { o.Credential = <app's user-assigned identity>; o.EnableTraceBasedLogsSampler = false; })`. The exporter (1.10.0) drops every log written inside a sampled span on .NET 11 ([Azure/azure-sdk-for-net#65038](https://github.com/Azure/azure-sdk-for-net/issues/65038)); turning the log sampler off fixes it and matches "logs aren't sampled" ([ADR 0021](../adr/0021-entra-only-telemetry-ingestion-with-unsampled-logs.md)).
- **Entra-only ingestion**: Application Insights local auth disabled; each app identity gets *Monitoring Metrics Publisher* on the Application Insights resource. Aspire has no role-assignment API for Application Insights, so the AppHost adds them with `ConfigureInfrastructure` ([ADR 0021](../adr/0021-entra-only-telemetry-ingestion-with-unsampled-logs.md)).
- `service.name` = Aspire resource name (`api`, `worker`, `orders-expire-unpaid`, …) → Application Insights cloud role name.
- Health-check requests (`/health/*`) excluded from tracing.

## Traces
**Sources enabled**
| Source | Gives us |
|---|---|
| ASP.NET Core 11 (native) | HTTP server spans with OpenTelemetry semantic-convention attributes — no extra instrumentation package |
| HttpClient | Outgoing HTTP |
| Aspire client integrations | SQL (EF Core / SqlClient), Service Bus, App Configuration |
| Azure SDK (`Azure.*`) | Azure calls (via the distro) |
| `Microsoft.FeatureManagement` | Flag evaluations on the current span (flags with telemetry enabled) |
| Durable Task | Orchestrations and activities |
| `Starter.Messaging` (ours) | Outbox write, relay send, consume/dispatch, inbox dedupe |
| `Starter.<Module>` (ours, optional) | Domain-level spans where useful |

**End-to-end correlation across the outbox**
- The outbox row stores `traceparent` at write time; the relay sends it on the message; the consumer starts its span with that context → API request → outbox → Service Bus → consumer → (workflow) is **one trace**.
- The relay's own span is *linked* to the original trace (it batches rows from many requests), per OpenTelemetry messaging conventions.
- ProblemDetails responses carry `traceId`.

**Caller identity on spans and logs**
- `enduser.id` = caller's `oid` (users and services), plus caller type (`user` / `service`) and client app ID (`azp`).
- On spans it becomes Application Insights' `user_AuthenticatedId`. On logs it's a log scope value, so it lands in `customDimensions["enduser.id"]`, not `user_AuthenticatedId`; runbook queries use the custom dimension ([ADR 0021](../adr/0021-entra-only-telemetry-ingestion-with-unsampled-logs.md)).
- Added by a small enrichment middleware in the API; in the Worker, taken from the message's `initiated-by` application property.
- Privacy note: `oid` is a pseudonymous identifier but still personal data (GDPR/POPIA); it's covered by telemetry retention (dev 30 days, prod 90 days) and documented in `docs/data-handling.md`.

**Sampling**
- Distro default: rate-limited, ~5 traces/second per instance; parent-based, so a sampled request stays fully sampled across API → Worker.
- dev: fixed ratio 1.0 (100%) via `AzureMonitor:SamplingRatio` in the AppHost's `SharedSettings:Environments:Dev`, a shared setting every host gets ([Configuration](configuration.md)). prod: distro default.
- Logs aren't sampled and carry the trace ID, so errors are never lost even when their trace isn't sampled.

## Metrics
**Built-in (no code)**: ASP.NET Core / Kestrel (request duration, active requests, rate-limiting, exceptions), HttpClient, .NET runtime, Application Insights standard metrics, Azure platform metrics (Container Apps, SQL, Service Bus, Redis).

**Custom — messaging (`Starter.Messaging` meter)**
| Metric | Type | Dimensions |
|---|---|---|
| `starter.outbox.pending` | gauge | module |
| `starter.outbox.oldest_pending_age` | gauge (s) | module |
| `starter.outbox.relayed` | counter | module, subject |
| `starter.messaging.handled` | counter | module, subject, outcome (`handled`/`duplicate`/`retry`/`poison`) |
| `starter.messaging.handle_duration` | histogram (s) | module, subject |
| `starter.messaging.settled` | counter | module, subject, settlement (`completed`/`redelivery-scheduled`/`abandoned`/`dead-lettered`) |

**Custom — per module (`Starter.<Module>` meter)**: a few business counters (e.g. `starter.orders.placed`). Low cardinality only — never IDs (including `oid`) as metric dimensions.

## Logs
- `ILogger` with **source-generated `[LoggerMessage]`** methods only; CA1848/CA2254 as errors.
- Levels: `Information` = business milestones and lifecycle; `Warning` = handled degradation; `Error` = needs attention; `Debug`/`Trace` off in Azure.
- **Redaction**: `Microsoft.Extensions.Compliance.Redaction` + data classification attributes on properties holding personal data; `[LogProperties]` logging redacts them automatically.
- Logs go to Application Insights via OpenTelemetry (not sampled). **Console logging off in Azure**; on locally.
- Container Apps system logs → Log Analytics.

## Synthetic monitoring
- Application Insights availability tests need a public endpoint; prod's API is internal-only.
- The **`smoke-test` Container Apps Job also runs on a schedule** (every 5 minutes) inside each environment: `/health/ready` + 401-without-token. A failed execution raises an alert. It calls the API by its in-environment name and skips the 401 check when there's no module ([Environments](environments.md), [ADR 0025](../adr/0025-run-smoke-tests-as-one-scheduled-job.md)).

## Alerts (as code, `Infrastructure/Observability.cs` + Bicep)
Alerts, action groups, diagnostic settings and the dashboard are Bicep templates under `Infrastructure/Bicep/`, referenced by the AppHost (Azure.Provisioning.Monitor is beta). Signals ([ADR 0021](../adr/0021-entra-only-telemetry-ingestion-with-unsampled-logs.md)): Container Apps Jobs' `Executions` metric with `state = Failed` (#1, #6); `RestartCount` (#7); Service Bus `DeadletteredMessages` by `EntityName` (#5); SQL `cpu_percent` / `log_write_percent` (#8); log alerts (`scheduledQueryRules`) on `customMetrics` for OpenTelemetry metrics (#4, #10) and on `requests` (#2, #3); the workspace's `Usage` table (#9). Replica counts use the `Replicas` metric's Average (its primary aggregation, Maximum, under-reports; [ADR 0019](../adr/0019-scale-the-worker-with-keda-and-managed-identity.md)).

| # | Signal | Condition (defaults, all parameters) | Severity prod / dev |
|---|---|---|---|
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

- Action groups: dev → team email; prod → team email + a parameterised webhook.
- Each alert description links to `docs/runbooks.md#<alert>`; the template ships a short runbook per alert.

## Dashboards (Azure Monitor dashboards with Grafana, as code)
- **Built-in**: Application Insights experiences and the Azure-managed Grafana dashboards for Application Insights and Container Apps — free, in the portal.
- **"Starter overview" dashboard**, Grafana JSON model committed under `src/Hosts/Starter.AppHost/Infrastructure/Dashboards/`, deployed per environment by the AppHost as an Azure resource:
  - API: request rate, error rate, p50/p95 latency per endpoint group and version.
  - Messaging per module: outbox pending + oldest age, relayed, handled by outcome, handle duration; DLQ counts per subscription.
  - Jobs: executions and failures per job; smoke-test status.
  - Feature flags: evaluations by flag and result.
  - Platform: replicas, restarts, SQL CPU/IO.
- Panels query Application Insights / Log Analytics / Azure Monitor metrics only.

## Cost controls
- Rate-limited trace sampling in prod; health checks not traced; `Debug` logs off in Azure; no console log duplication.
- Retention: dev 30 days, prod 90 days.
- **Dev Log Analytics daily cap** (default 1 GB/day); **no cap in prod** — alert 9 instead.
- Metric dimensions from an allow-list per meter (architecture test).

## Tests
- Integration tests with in-memory exporters: outbox → consumer path produces one trace; `enduser.id` present on API and consumer spans; `starter.messaging.handled` increments with the right outcome; redaction never emits a classified value.
- Architecture tests: logging only via `[LoggerMessage]` (analyzer); meters/sources named `Starter.*`; metric tags from the allow-list.


## Related decisions

- [ADR 0007: Model platform constraints in the AppHost](../adr/0007-model-platform-constraints-in-the-apphost.md)
- [ADR 0021: Entra-only telemetry ingestion with unsampled logs](../adr/0021-entra-only-telemetry-ingestion-with-unsampled-logs.md)
- [ADR 0024: Deploy Azure Monitor dashboards with Grafana as Bicep](../adr/0024-deploy-grafana-dashboards-as-bicep.md)
- [ADR 0025: Run smoke tests as one scheduled job inside the environment](../adr/0025-run-smoke-tests-as-one-scheduled-job.md)
