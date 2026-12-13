# 0021. Entra-only telemetry ingestion with unsampled logs

- **Status:** Accepted
- **Date:** 2026-12-03
- **Related:** [Observability](../architecture/observability.md), [ADR 0007](0007-model-platform-constraints-in-the-apphost.md)

## Context

Application Insights should accept telemetry only from the apps' managed identities, with no instrumentation-key ingestion. The apps use the Azure Monitor OpenTelemetry Distro. Alerts and dashboards need dependable signals for jobs, replicas, dead letters and custom metrics.

## Decision

- Disable local auth on Application Insights. Each app identity gets **Monitoring Metrics Publisher**. Aspire has no role-assignment API for Application Insights, so the AppHost adds the roles with `ConfigureInfrastructure`.
- Call `UseAzureMonitor` with `Credential` set to the app's user-assigned identity and `EnableTraceBasedLogsSampler = false`. Logs aren't sampled.
- `enduser.id` (the caller's `oid`) goes on spans as a tag and on logs as a scope value.
- Alerts, action groups and diagnostic settings are Bicep templates referenced by the AppHost, because Azure.Provisioning.Monitor is beta.
- Hosts log `Azure.Identity` at Warning.

## Alternatives considered

- **Keep local auth enabled and restrict ingestion by network.** Not needed: Entra-only ingestion works.

## Consequences

- The trace-based log sampler (seen on exporter 1.10.0; the template's distro 1.6.0 resolves 1.8.3) drops every log written inside a sampled span on .NET 11. DiagnosticSource 11 sets the W3C random trace ID bit, and the sampler's check doesn't expect it ([Azure/azure-sdk-for-net#65038](https://github.com/Azure/azure-sdk-for-net/issues/65038)). Logs from requests, handlers and jobs would vanish in Azure while appearing locally. Keep the sampler off even after a fixed exporter ships, because the design wants logs unsampled.
- On spans, `enduser.id` becomes `user_AuthenticatedId`. On logs it lands in `customDimensions["enduser.id"]`, so runbook queries use the custom dimension.
- OpenTelemetry metrics arrive in `customMetrics`: counters in `valueSum`, gauges in `valueMax`. The distro records HttpClient metrics for its own ingestion calls, so dashboards filter on `name startswith "starter."`.
- Alert signals:
  - Service Bus `DeadletteredMessages` by `EntityName` covers dead letters, and SQL `cpu_percent` / `log_write_percent` cover SQL pressure, as metric alerts.
  - Smoke-test and job failures and app restarts are log alerts over the environment's `ContainerAppSystemLogs_CL`, although Container Apps Jobs' `Executions` metric (`state = Failed`) and `RestartCount` carry the same signals. Container Apps Jobs don't support multi-resource metric alerts, and the alerts deploy before the compute they would scope. The log alerts skip query validation, because a new workspace has no Container Apps tables yet.
  - Log alerts over `customMetrics`, `requests` and `Usage` cover the rest.
- `Azure.Identity` logs every MSAL cache lookup at Information, which is noise.

## Evidence

Spike S12 (2026-12-03), on Azure.Monitor.OpenTelemetry.AspNetCore 1.6.0 (exporter 1.10.0) and Aspire 17.0.0. A POST with only the instrumentation key returned 401, while the apps' telemetry arrived with `cloud_RoleName` set to the Aspire resource name. Of six log variants, only the three outside a span arrived until the sampler was turned off, after which all six arrived with correct `operation_Id`. A log alert over a custom metric fired on its first evaluation.

The spike code was in `spikes/S12-dev-features` up to commit `2129602`.
