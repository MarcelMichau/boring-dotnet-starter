# Retries and dead letters

Check the subscription’s ordering mode first. It determines whether a failed delivery waits in the session or returns as a scheduled message.

## Failure handling

| Situation | Unordered subscription | Ordered (session) subscription |
| --- | --- | --- |
| Transient exception (SQL timeout, throttling) or any unexpected exception | In-process retry via a resilience pipeline (3 tries, exponential backoff + jitter), then as `RetryLater` | Same, then as `RetryLater` |
| Handler returns `RetryLater` | Schedule a targeted copy (`DeliverTo` = this subscription, `OriginalMessageId` kept, `RedeliveryCount` + 1) after the next `Messaging:RedeliveryIntervals` entry (default 1, 5, 15 minutes; `After` replaces one but still counts), then complete the original | Hold the session for `2^DeliveryCount` seconds (or `After`), at most 60 s, then abandon; Service Bus redelivers |
| Redeliveries run out | Dead-letter with reason `retries-exhausted` and the last failure (cut to 1,024 characters) | `MaxDeliveryCount` (10) dead-letters, after roughly 6–8 minutes |
| Poison (can't deserialise, unknown Subject, handler returns `Poison`) | Dead-letter immediately, reason `poison` | Same |
| Scheduling the copy fails | Abandon the original; Service Bus redelivers it | — |

- **Why**: abandoning makes Service Bus redeliver at once, so ten deliveries happened within seconds and a short outage dead-lettered everything that arrived during it.
- **Order of operations**: the copy is scheduled before the original is completed. A crash in between leaves a duplicate copy, which the inbox absorbs; a message is never lost. `MaxDeliveryCount` stays as the safety net for crashes and lost locks.
- **Why ordered subscriptions don't schedule copies**: a copy would jump ahead of that aggregate's later messages. Each wait uses one of the `MaxConcurrentSessions` slots, which is acceptable because the session is blocked anyway.
- **Settings**: `Messaging:RedeliveryIntervals` takes 1 to 10 entries, each from 1 second to 1 day, validated on start.
- **Telemetry**: counter `starter.messaging.settled{module, subject, settlement}` (`completed`, `redelivery-scheduled`, `abandoned`, `dead-lettered`); an information log per scheduled redelivery; `starter.messaging.settlement` on the Service Bus SDK's processing span.
- **Alerting**: dead-lettered message count > 0 per subscription (see [Observability](../concepts/observability.md)). No alert on redeliveries.

## Dead-letter replay job

- Manual-trigger Container Apps Job built from the Worker project: `job dlq-replay --subscription orders/billing [--subject …] [--since …] [--max 100] [--dry-run]`.
- For each dead-lettered message: sends a targeted copy (`TargetedCopy.For`, shared with delayed redelivery) to the topic with a **new** `MessageId`, `DeliverTo = billing`, `OriginalMessageId = <original>`, same body/Subject/SessionId/`initiated-by`, and **no** `RedeliveryCount`, so it gets the full redelivery schedule again; then completes the dead letter. Only the target subscription receives it.
- `--subject` and `--since` narrow the selection. The job reads past dead letters that don't match and releases them when it finishes.
- `--dry-run` lists what would be replayed without changing anything.
- Every replay is logged (job execution ID, counts per subject).
- Permissions: Service Bus Data Sender and Data Receiver on the namespace, like the Worker (Aspire assigns the roles at namespace scope).
