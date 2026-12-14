---
description: Trace a request from the API to its dependencies using Aspire or Application Insights.
---
# Investigate a request

Trace one slow or failed request before changing configuration. Start with the environment, UTC time, HTTP method, route and response status. Keep tokens, request bodies and personal data out of incident notes.

## 1. Find the server span

Locally, [place an order](../getting-started/first-order.md) and open **Traces** in the Aspire dashboard. Select the API's `POST` for Orders, or list recent traces from the solution root.

```sh
dotnet aspire otel traces api --limit 20
```

In Azure, open the environment's Application Insights resource and find the request in transaction search. Filter by time and operation. If you have a trace ID, match it against the operation ID.

## 2. Identify the first failure

Open the trace and compare the server duration with its child spans. A 401 before SQL points to authentication. For a long SQL span, compare other calls to the same dependency in the same window. Check correlated logs for the first exception.

A 201 means the API saved the order. If the order stays placed, follow the outbox relay and Worker consumer. Use **Outbox stuck** in the generated `docs/runbooks.md` before considering [dead-letter replay](replay-dead-letters.md).

## 3. Confirm recovery

Repeat with a fresh order and idempotency key. Compare status, duration and the final order state. If the trace is missing, check the selected environment, time range and [telemetry sampling](../reference/telemetry.md).
