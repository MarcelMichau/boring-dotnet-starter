# Messaging flow — v3, settled (2026-12-02)

Scope: how a business change in one module becomes an event that other modules (and the module itself) handle reliably, using Azure SQL + Azure Service Bus.

## Settled decisions
- **Cross-module events always go through Service Bus**, even though modules share a deployable. No in-memory shortcut between modules.
- **Plain Service Bus properties** for the envelope (no CloudEvents).
- **Ordering is opt-in per subscription**, via Service Bus sessions.
- **Dead-letter replay ships as a manual Container Apps Job.**
- **The initiating actor travels with every message** (`initiated-by`), feeding the audit trail's `OnBehalfOfId` and telemetry's `enduser.id` in consumers.

## Guarantees
- **At-least-once delivery, effectively-once handling.** Events are never lost (transactional outbox) and never handled twice (inbox per consumer).
- **No ordering by default.** Handlers must tolerate out-of-order events unless their subscription opts into sessions.
- **The API never talks to Service Bus.** It only writes outbox rows. Only the Worker (and the replay job) hold Service Bus rights.

## End-to-end flow (OrderPlaced → Billing)

```
API request
  └─ PlaceOrderHandler: order = Order.Place(...)        // aggregate raises OrderPlaced (domain event)
     └─ db.SaveChangesAsync()
        ├─ interceptor dispatches OrderPlaced to in-module handlers
        │    └─ OrderPlacedPublisher maps it to Contracts.OrderPlacedV1
        │       and adds an OutboxMessage (with InitiatedBy = caller's oid) to the same DbContext
        ├─ interceptor writes the AuditEntry (see design-audit.md)
        └─ ONE SQL transaction commits: orders.Orders + orders.OutboxMessages + orders.AuditEntries

Worker: OutboxRelay (one active instance per module)
  └─ reads unsent rows in Id order
     └─ sends to Service Bus topic "orders" (MessageId = outbox Id, SessionId = OrderingKey,
        initiated-by = InitiatedBy)
        └─ marks rows sent

Service Bus
  └─ topic "orders" → subscription "billing" (filter: Subject in events Billing handles)

Worker: subscription processor "orders/billing"
  └─ sets ICurrentActor (on behalf of initiated-by) → deserialises by Subject
     → IIntegrationEventHandler<OrderPlacedV1> in Billing module
     └─ ONE SQL transaction: Billing's changes + billing.AuditEntries + billing.InboxMessages row
        └─ Complete message
```

## Outbox
Table per module schema, e.g. `orders.OutboxMessages`:

| Column | Notes |
|---|---|
| `Id` | `Guid.CreateVersion7()` — time-ordered; becomes the Service Bus `MessageId` |
| `Type` | Subject, e.g. `orders.order-placed.v1` |
| `Payload` | JSON (System.Text.Json source-generated context in the Contracts project) |
| `OrderingKey` | Aggregate ID (e.g. order ID); always set, becomes `SessionId` |
| `InitiatedBy` | `oid` of the actor whose request caused the event (or the original `initiated-by` when a consumer publishes further events); becomes the `initiated-by` application property |
| `OccurredAt` | UTC |
| `TraceParent` | W3C trace context captured at write time, so the trace continues across the hop |
| `SentAt` | null until relayed; filtered index on `SentAt IS NULL` |
| `Attempts`, `LastError` | relay diagnostics |

- **Writing**: an EF Core `SaveChangesInterceptor` collects domain events from tracked aggregates and dispatches them to in-module handlers before commit; handlers may add outbox rows. Loops until no new events. Audit entries are written by the same interceptor. Everything commits in one transaction.
- **Relaying**: `OutboxRelay` `BackgroundService` in the Worker, one loop per module. **Exactly one replica relays a given module at a time**, holding a SQL application lock (`sp_getapplock`, session-scoped) on `outbox-relay:<module>`; other replicas wait on the lock and take over if the holder dies. This preserves `Id` (= write) order, which ordered subscriptions depend on. Polls every 1s (configurable), batch of 100, sends with `ServiceBusSender.SendMessagesAsync`, then sets `SentAt`.
- **Crash between send and `SentAt` update** → row is resent. Harmless: Service Bus duplicate detection drops it within the window, and the consumer inbox catches anything later.
- **Cleanup**: scheduled job deletes sent rows older than 7 days.

## Service Bus topology
- **One topic per module**: `orders`, `billing`, … The module is the only publisher to its topic.
- **One subscription per consuming module**: `orders/billing`, `orders/shipping`. A module's own subscription (`orders/orders`) carries its internal async work, so there is no separate queue type to manage.
- Each subscription uses the SQL filter `sys.Label IN (<subjects of the declared handlers>) AND (ReplayTo IS NULL OR ReplayTo = '<subscription name>')`. `sys.Label` is the broker SQL name for `ServiceBusMessage.Subject`. [Microsoft Learn](https://learn.microsoft.com/en-us/azure/service-bus-messaging/service-bus-filter-examples#filter-on-system-properties)
- **Topic settings**: duplicate detection on (10-minute window).
- **Subscription settings**: `MaxDeliveryCount = 10`, lock duration 1 min, dead-lettering on filter evaluation errors, `RequiresSession` per the module's ordering choice.
- **Declared in the AppHost** with `AddServiceBusTopic` / `AddServiceBusSubscription(...).WithProperties(...)`, so the same topology is provisioned in Azure by `aspire deploy` and in the local emulator. Apps get data-plane roles only.
- `ModuleCatalog.All` supplies each module's validated `Messaging` declaration. The publisher lists its contracts and source-generated JSON metadata in `Publications`. The consumer lists its typed handlers on each subscription, with the source topic, subscription name and ordering choice. The AppHost derives filter subjects from those handlers. The API uses the metadata to write its outbox. The Worker uses it to dispatch to the declared handlers.
- **Composition checks** reject duplicate subjects, a consumer whose event type is missing from its source topic, a subscription without a handler, and multiple handlers for a subject in one module. Rule 13 also checks that every concrete integration-event handler is declared.

## Ordering (opt-in)
- The publisher always sets `SessionId = OrderingKey` (the aggregate ID), so any consumer can opt in later without the publisher changing.
- An **ordered** subscription → `RequiresSession = true` and a `ServiceBusSessionProcessor`. Messages for one order are handled one at a time, in send order; different orders still run in parallel (`MaxConcurrentSessions`, default 8).
- Trade-off: on an ordered subscription, a message that keeps failing blocks later messages for **that same order** until it dead-letters.

## Message format (plain Service Bus properties)
- Body: JSON of the Contracts record (`OrderPlacedV1`).
- `MessageId` = outbox Id; `Subject` = `orders.order-placed.v1`; `ContentType` = `application/json`; `SessionId` = ordering key; `CorrelationId` = originating request's correlation ID.
- Application properties: `traceparent`; `initiated-by` (actor `oid`); on replays only, `ReplayTo` and `OriginalMessageId`.

## Consuming
- One processor per subscription in the Worker (Aspire `Aspire.Azure.Messaging.ServiceBus` client integration, managed identity).
- PeekLock, `AutoCompleteMessages = false`, `MaxConcurrentCalls` (or `MaxConcurrentSessions`) default 8, lock auto-renewal up to 5 min.
- Before dispatch, the processor sets `ICurrentActor` (Worker identity, on behalf of `initiated-by`) and `enduser.id` on the consumer span.
- Dispatcher: `Subject` → declared contract type → the consuming module's typed handler. The inbox identifies the handler by consuming module and subject, so renaming the handler preserves deduplication.
- **Inbox** in the consuming module's schema: `billing.InboxMessages(MessageId, Handler, ProcessedAt)`, PK `(MessageId, Handler)`. Key is `OriginalMessageId ?? MessageId`. Handler work + audit entry + inbox insert commit together. Duplicate key → already handled → just Complete.
- Handlers return a union: `union HandleResult(Handled, RetryLater, Poison)`.

## Failure handling
| Situation | Action |
|---|---|
| Transient (SQL timeout, throttling) | In-process retry via Microsoft.Extensions.Resilience pipeline (3 tries, exponential backoff + jitter), then Abandon. Service Bus redelivers; after 10 deliveries → dead-letter queue |
| Handler returns `RetryLater` | Abandon (same path as above) |
| Poison (can't deserialise, unknown Subject, handler returns `Poison`) | Dead-letter immediately with reason + description |
| Unexpected exception | Treated as transient |

- **Alerting**: dead-lettered message count > 0 per subscription (see `design-observability.md`).

## Dead-letter replay job
- Manual-trigger Container Apps Job built from the Worker project: `job dlq-replay --subscription orders/billing [--subject …] [--since …] [--max 100] [--dry-run]`.
- For each dead-lettered message: sends a copy to the topic with a **new** `MessageId`, `ReplayTo = billing`, `OriginalMessageId = <original>`, same body/Subject/SessionId/`initiated-by`; then completes the dead-letter copy. Only the target subscription receives it.
- `--dry-run` lists what would be replayed without changing anything.
- Every replay is logged (job execution ID, counts per subject).
- Permissions: Service Bus Data Receiver on the subscription's DLQ, Data Sender on the topic.

## Scaling
- Worker keeps `minReplicas = 1` (the outbox relay must always run).
- KEDA `azure-servicebus` scale rule per subscription, authenticated with the Worker's managed identity.

## Long workflows
- A consumer that starts a Durable Task orchestration uses a deterministic instance ID (e.g. `fulfil-order-{orderId}`) **and** dedupe statuses `Pending, Running, Completed, Failed`, and treats `OrchestrationAlreadyExistsException` as handled, so a redelivered message can't start it twice. Without dedupe statuses a completed instance is restarted (S13). Re-running a failed instance is a deliberate act (new ID or purge), never a side effect of redelivery.

## Event versioning
- Additive, optional fields: change the record in place.
- Breaking change: new type `OrderPlacedV2` with Subject `orders.order-placed.v2`; publish both until every consumer has moved, then retire V1.

## Local development & tests
- Service Bus emulator via `RunAsEmulator()`; topology from the same AppHost declaration. The emulator refuses a topic without subscriptions, so locally such a topic (a new module's) gets a `no-subscribers` subscription with the filter `1=0`; Azure keeps none (approved 2026-12-03, phase 7).
- Tests (see `design-testing.md`) assert: place order → Billing inbox row; duplicate delivery handled once; poison → dead-lettered; replay → handled once by the target only; ordered subscription keeps order; `initiated-by` reaches the consumer's audit entry and span.
