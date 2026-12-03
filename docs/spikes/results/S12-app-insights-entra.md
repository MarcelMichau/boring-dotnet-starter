# S12 — Application Insights Entra-only ingestion (and the alert signals)

- **Date**: 2026-12-03
- **Outcome**: pass, with one blocking SDK bug and its workaround. With local auth disabled and Monitoring Metrics Publisher on each app identity, traces, metrics and logs arrive under the app's own identity. The distro (exporter 1.10.0) drops every log written inside a sampled span on .NET 11. One option fixes it, and it matches the design anyway ("logs aren't sampled"). The alert signals for phase 6 were checked on the same deployment.
- **Versions**:
  - .NET SDK 11.0.100, Aspire 17.0.0;
  - Azure.Monitor.OpenTelemetry.AspNetCore 1.6.0 (Azure.Monitor.OpenTelemetry.Exporter 1.10.0);
  - OpenTelemetry 1.21.0, System.Diagnostics.DiagnosticSource 11.0.0;
  - Azure.Identity 1.21.0.
- **Where**: `rg-spike-12` (`southafricanorth`, approved), shared with S10, S13 and S15.

## What was tested

[spikes/S12-dev-features](../../../spikes/S12-dev-features/):
- **The AppHost:**
  - Log Analytics, and Application Insights with `DisableLocalAuth = true`;
  - a user-assigned identity per app;
  - Monitoring Metrics Publisher on Application Insights for each identity.
- **The Worker:**
  - `UseAzureMonitor(o => o.Credential = new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(AZURE_CLIENT_ID)))` with `SamplingRatio = 1`;
  - a `Starter.Messaging` meter (`starter.outbox.pending` gauge, `starter.messaging.handled` counter);
  - `enduser.id` set as a span tag and as a log scope value.
- **A `logtest` job** writes six log variants, inside and outside a span, with and without scopes.
- **A log alert and an action group** (Bicep) over the gauge.
- **A scheduled job that always fails,** for the job-failure signal.
- **Metric definitions read** for Container Apps, Container Apps Jobs, Service Bus and App Configuration.

## Evidence

- **Entra-only ingestion.**
  - A POST of an event to the resource's `/v2.1/track` with only the instrumentation key returned **401**.
  - The apps' telemetry arrived: requests, dependencies, traces and customMetrics with `cloud_RoleName` = the Aspire resource name (`worker`, `sender`).
  - `service.name` is the resource name with no code: Aspire sets `OTEL_SERVICE_NAME`.
- **Role assignment gap.** Aspire 17 has no `WithRoleAssignments` overload for Application Insights. `ConfigureInfrastructure` on the Application Insights resource adds `component.CreateRoleAssignment(ApplicationInsightsBuiltInRole.MonitoringMetricsPublisher, ServicePrincipal, <identity principalId>)`. The identity's `PrincipalId` output becomes a module parameter, and the deploy succeeds.
- **Logs inside spans dropped** ([Azure/azure-sdk-for-net#65038](https://github.com/Azure/azure-sdk-for-net/issues/65038), a duplicate of #61704).
  - Of the six variants, only the three written outside any span arrived.
  - The cause is in `EnableTraceBasedLogsSampler`, which is on by default. Its `LogFilteringProcessor` checks `TraceFlags == Recorded`, but DiagnosticSource 11 also sets the W3C `RandomTraceId` bit (flags 0x03), so every log under a sampled span is discarded silently.
  - The Worker's consumer logs (inside its `consume` span) never reached Application Insights. The same lines were in `ContainerAppConsoleLogs_CL`.
  - The fix is in exporter 1.11.0-beta.1 only. With `EnableTraceBasedLogsSampler = false`, all six variants arrived, and the three inside the span carry its `operation_Id`.
- **`enduser.id`.**
  - As a span tag, it becomes the request's `user_AuthenticatedId`.
  - On logs, a scope value lands in `customDimensions["enduser.id"]` and **not** in `user_AuthenticatedId`. The span's tag doesn't reach the log either. Queries for a user's logs use `customDimensions`.
- **OpenTelemetry metrics in `customMetrics`.**
  - Gauge and counter values arrive per export interval (60 seconds) with their tags in `customDimensions` (`{"module":"orders"}`).
  - Sums use `valueSum`, gauges `valueMax`.
  - The distro also records HttpClient metrics for its own calls to the ingestion and Live Metrics endpoints. That's noise for dashboards, so filter on `name startswith "starter."` or `server.address`.
- **Log alert over a custom metric** (`Microsoft.Insights/scheduledQueryRules@2023-12-01`, scoped to Application Insights):
  - the query is `customMetrics | where name == "starter.outbox.pending" | summarize value = max(valueMax) by module`, with a `module` dimension and a threshold of 2;
  - it **fired** (Sev3) on its first evaluation, through the action group (`2024-10-01-preview`, `location: global`, no receivers in the spike).
- **Alert signals for the design's alert table:**
  - **Container Apps Jobs** (`Microsoft.App/jobs`): the metric `Executions` with dimensions `state`, `jobName` and `executionName`. The failing job reported `state = Failed` for each execution (10 per hour at `*/10`). This one signal covers alert #1 (smoke test) and #6 (job failures).
  - **Container Apps:** `Replicas`, with Average, not the primary Maximum (see S10). `RestartCount` covers alert #7.
  - **Service Bus:** `DeadletteredMessages` has one dimension, `EntityName` (alert #5). Its diagnostic categories are `OperationalLogs`, `VNetAndIPFilteringLogs`, `RuntimeAuditLogs`, `ApplicationMetricsLogs`, `DiagnosticErrorLogs` and `DataDRLogs`.
  - **App Configuration:** the diagnostic categories are `HttpRequest`, `Audit` and `AllMetrics`. `Audit` is the category the phase 4 deferral asked about.
- **Noise.** `Azure.Identity` logs every MSAL cache lookup at Information. The template's hosts set `Azure.Core` to Warning, but `Azure.Identity` is a separate category.

## Surprises / differences from the design docs

- The design assumes the distro just works on .NET 11. Until exporter 1.11 is stable, `EnableTraceBasedLogsSampler` must be off, or logs inside requests, message handlers and jobs are lost in Azure while appearing fine locally (OTLP isn't affected). Turning it off matches the design's "Logs aren't sampled", so nothing else changes.
- "`enduser.id` on spans and logs": on logs it's a custom dimension, not the Application Insights user field. The runbook queries must say so.
- Monitoring resources aren't in Aspire, and Azure.Provisioning.Monitor is still beta (1.0.0-beta.2). Alerts, action groups and diagnostic settings will be Bicep templates referenced by the AppHost, like the Entra ones. The design says "as code, deployed by the AppHost", which still holds.

## Proposed design changes (approved 2026-12-03, applied)

1. **`design-observability.md`, Wiring:** `UseAzureMonitor` sets `Credential` to the app's user-assigned identity and `EnableTraceBasedLogsSampler = false` (Azure/azure-sdk-for-net#65038). Revisit when a stable exporter carries the fix. Even then, keep it off: the design wants logs unsampled.
2. **`design-observability.md`:** `enduser.id` on logs is a scope value, queried as `customDimensions["enduser.id"]`.
3. **`design-observability.md`, Alerts:** alerts are Bicep under `Infrastructure/Bicep/`. Metric alerts on platform metrics:
   - `Executions` with `state = Failed`, per job (#1, #6);
   - `RestartCount` (#7);
   - `DeadletteredMessages` by `EntityName` (#5);
   - SQL `cpu_percent` and `log_write_percent` (#8).

   Log alerts (`scheduledQueryRules`) on `customMetrics` for the OpenTelemetry metrics (#4, #10) and on `requests` (#2, #3). Ingestion (#9) uses the workspace's `Usage` table.
4. **Hosts' `appsettings.json`:** `Azure.Identity` at Warning.

## Cleanup done

After S10, S13 and S15 too:
- I deleted the apps and jobs, then the environment directly, then `rg-spike-12`. A subscription query afterwards confirmed it no longer exists;
- I removed my temporary Monitoring Metrics Publisher assignment along with it, since it was scoped to the resource group's Application Insights.

The Microsoft.DurableTask and Microsoft.Dashboard resource providers stay registered on the subscription; registration costs nothing.
