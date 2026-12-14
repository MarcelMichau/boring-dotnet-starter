# Observability

Start in Aspire for local traces and in Azure Monitor for a deployed environment. Use the [telemetry reference](../reference/telemetry.md) to interpret signals and the [alert catalogue](../reference/alerts.md) to investigate failures.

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
- In Azure (`APPLICATIONINSIGHTS_CONNECTION_STRING` present, injected by the AppHost from an `AddAzureApplicationInsights` resource): `.UseAzureMonitor(o => { o.Credential = <app's user-assigned identity>; o.EnableTraceBasedLogsSampler = false; })`. The trace-based log sampler dropped every log written inside a sampled span on .NET 11 (seen on exporter 1.10.0, [Azure/azure-sdk-for-net#65038](https://github.com/Azure/azure-sdk-for-net/issues/65038)); turning it off fixes that and matches "logs aren't sampled", whatever exporter version the distro resolves ([ADR 0021](../adr/0021-entra-only-telemetry-ingestion-with-unsampled-logs.md)).
- **Entra-only ingestion**: Application Insights local auth disabled; each app identity gets *Monitoring Metrics Publisher* on the Application Insights resource. Aspire has no role-assignment API for Application Insights, so the AppHost adds them with `ConfigureInfrastructure` ([ADR 0021](../adr/0021-entra-only-telemetry-ingestion-with-unsampled-logs.md)).
- `service.name` = Aspire resource name (`api`, `worker`, `orders-expire-unpaid`, …) → Application Insights cloud role name.
- Health-check requests (`/health/*`) excluded from tracing.

## Cost controls

- Rate-limited trace sampling in prod; health checks not traced; `Debug` logs off in Azure; no console log duplication.
- Retention: dev 30 days, prod 90 days.
- **Dev Log Analytics daily cap** (default 1 GB/day); **no cap in prod** — alert 9 instead.
- Metric dimensions from an allow-list per meter (architecture test).

## Tests

- Integration tests: the outbox row captures `traceparent` and the relay forwards it on the message; `enduser.id` is present on API and consumer spans; metrics keep to allow-listed tags; redaction never emits a classified value. No test follows one trace end to end across processes.
- Logging only via `[LoggerMessage]` (analyzers CA1848/CA2254); meters/sources named `Starter.*` and metric tags from the allow-list (architecture rule 18).

## Related decisions

- [ADR 0007: Model platform constraints in the AppHost](../adr/0007-model-platform-constraints-in-the-apphost.md)
- [ADR 0021: Entra-only telemetry ingestion with unsampled logs](../adr/0021-entra-only-telemetry-ingestion-with-unsampled-logs.md)
- [ADR 0024: Deploy Azure Monitor dashboards with Grafana as Bicep](../adr/0024-deploy-grafana-dashboards-as-bicep.md)
- [ADR 0025: Run smoke tests as one scheduled job inside the environment](../adr/0025-run-smoke-tests-as-one-scheduled-job.md)
