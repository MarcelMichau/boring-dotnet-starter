# Traces, metrics and logs

Follow a request across the API, message relay and consumer using trace context. The caller and the identity performing the work can differ.

## Traces

### Sources enabled

| Source | Gives us |
| --- | --- |
| ASP.NET Core 11 (native) | HTTP server spans with OpenTelemetry semantic-convention attributes — no extra instrumentation package |
| HttpClient | Outgoing HTTP |
| Aspire client integrations | SQL (EF Core / SqlClient), Service Bus, App Configuration |
| Azure SDK (`Azure.*`) | Azure calls (via the distro) |
| `Microsoft.FeatureManagement` | Flag evaluations on the current span (flags with telemetry enabled) |
| Durable Task | Orchestrations and activities |
| `Starter.Messaging` (ours) | Outbox write, relay send, consume/dispatch, inbox dedupe |
| `Starter.<Module>` (ours, optional) | Domain-level spans where useful |

### End-to-end correlation across the outbox

- The outbox row stores `traceparent` at write time; the relay sends it on the message; the consumer starts its span with that context → API request → outbox → Service Bus → consumer → (workflow) is **one trace**.
- The relay's own span is *linked* to the original trace (it batches rows from many requests), per OpenTelemetry messaging conventions.
- ProblemDetails responses carry `traceId`.

### Caller identity on spans and logs

- `enduser.id` = caller's `oid` (users and services), plus caller type (`user` / `service`) and client app ID (`azp`).
- On spans it becomes Application Insights' `user_AuthenticatedId`. On logs it's a log scope value, so it lands in `customDimensions["enduser.id"]`, not `user_AuthenticatedId`; runbook queries use the custom dimension ([ADR 0021](../adr/0021-entra-only-telemetry-ingestion-with-unsampled-logs.md)).
- Added by a small enrichment middleware in the API; in the Worker, taken from the message's `initiated-by` application property.
- Privacy note: `oid` is a pseudonymous identifier but still personal data (GDPR/POPIA); it's covered by telemetry retention (dev 30 days, prod 90 days) and documented in `docs/data-handling.md`.

### Sampling

- Distro default: rate-limited, ~5 traces/second per instance; parent-based, so a sampled request stays fully sampled across API → Worker.
- dev: fixed ratio 1.0 (100%) via `AzureMonitor:SamplingRatio` in the AppHost's `SharedSettings:Environments:Dev`, a shared setting every host gets ([Configuration](../concepts/configuration.md)). prod: distro default.
- Logs aren't sampled and carry the trace ID, so errors are never lost even when their trace isn't sampled.

## Metrics

**Built-in (no code)**: ASP.NET Core / Kestrel (request duration, active requests, rate-limiting, exceptions), HttpClient, .NET runtime, Application Insights standard metrics, Azure platform metrics (Container Apps, SQL, Service Bus).

### Custom — messaging (`Starter.Messaging` meter)

| Metric | Type | Dimensions |
| --- | --- | --- |
| `starter.outbox.pending` | gauge | module |
| `starter.outbox.oldest_pending_age` | gauge (s) | module |
| `starter.outbox.relayed` | counter | module, subject |
| `starter.messaging.handled` | counter | module, subject, outcome (`handled`/`duplicate`/`retry`/`poison`) |
| `starter.messaging.handle_duration` | histogram (s) | module, subject |
| `starter.messaging.settled` | counter | module, subject, settlement (`completed`/`redelivery-scheduled`/`abandoned`/`dead-lettered`) |

**Custom — per module (`Starter.<Module>` meter)**: none in the template. A module that adds business counters names them `starter.<module>.*`. Low cardinality only — never IDs (including `oid`) as metric dimensions.

## Logs

- `ILogger` with **source-generated `[LoggerMessage]`** methods only; CA1848/CA2254 as errors.
- Levels: `Information` = business milestones and lifecycle; `Warning` = handled degradation; `Error` = needs attention; `Debug`/`Trace` off in Azure.
- **Redaction**: `Microsoft.Extensions.Compliance.Redaction` + data classification attributes on properties holding personal data; `[LogProperties]` logging redacts them automatically.
- Logs go to Application Insights via OpenTelemetry (not sampled). **Console logging off in Azure**; on locally.
- Container Apps system logs → Log Analytics.
