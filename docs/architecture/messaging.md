# Messaging

Scope: how a business change in one module becomes an event that other modules (and the module itself) handle reliably, using Azure SQL + Azure Service Bus.

## Key decisions
- **Cross-module events always go through Service Bus**, even though modules share a deployable. No in-memory shortcut between modules.
- **Plain Service Bus properties** for the envelope (no CloudEvents).
- **Ordering is opt-in per subscription**, via Service Bus sessions.
- **Dead-letter replay ships as a manual Container Apps Job.**
- **The initiating actor travels with every message** (`initiated-by`), feeding the audit trail's `OnBehalfOfId` and telemetry's `enduser.id` in consumers.
- **Failure over time is handled**: outbox rows that could never be sent are rejected when written; the relay sends in database sequence order and backs off on failure; failing messages are redelivered after a delay instead of at once. These patterns came from a comparison with MassTransit ([ADR 0028](../adr/0028-build-messaging-on-the-service-bus-sdk.md)).

## Guarantees
- **At-least-once delivery, effectively-once handling.** Events are never lost (transactional outbox) and never handled twice (inbox per consumer).
- **No ordering by default.** Handlers must tolerate out-of-order events unless their subscription opts into sessions.
- **Ordered subscriptions see one aggregate's events in commit order**, for events written in a transaction that also changes that aggregate. Events added in one transaction keep the order they were added in. An event written without changing its aggregate (a consumer that publishes about an order it only read) has no ordering guarantee against that aggregate's other events.
- **The API never talks to Service Bus.** It only writes outbox rows. Only the Worker and jobs that declare Service Bus access (such as `dlq-replay`) hold Service Bus rights.

## End-to-end flow (OrderPlaced → Billing)

```
API request
  └─ PlaceOrderHandler: order = Order.Place(...)        // aggregate raises OrderPlaced (domain event)
     └─ db.SaveChangesAsync()
        ├─ interceptor dispatches OrderPlaced to in-module handlers
        │    └─ OrderPlacedPublisher maps it to Contracts.OrderPlacedV1
        │       and adds an OutboxMessage (with InitiatedBy = caller's oid) to the same DbContext
        ├─ interceptor writes the AuditEntry (see [Audit](audit.md))
        └─ ONE SQL transaction commits: orders.Orders + orders.OutboxMessages + orders.AuditEntries

Worker: OutboxRelay (one active instance per module)
  └─ reads unsent rows in SequenceNumber order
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
| `SequenceNumber` | `bigint`, clustered primary key: the send order. Taken from the module schema's `OutboxSequence` (`NEXT VALUE FOR`) when the row is added, not an `IDENTITY` (EF inserts several rows in one `MERGE`, whose identity order SQL Server doesn't guarantee) |
| `Id` | `Guid.CreateVersion7()`, unique index; becomes the Service Bus `MessageId` |
| `Type` | Subject, e.g. `orders.order-placed.v1` |
| `Payload` | JSON (System.Text.Json source-generated context in the Contracts project); at most 192 KB as UTF-8 |
| `OrderingKey` | Aggregate ID (e.g. order ID); always set, 1–128 characters (the `SessionId` limit), becomes `SessionId` |
| `InitiatedBy` | `oid` of the actor whose request caused the event (or the original `initiated-by` when a consumer publishes further events); becomes the `initiated-by` application property |
| `OccurredAt` | UTC |
| `TraceParent` | W3C trace context captured at write time, so the trace continues across the hop |
| `SentAt` | null until relayed; filtered index on `SequenceNumber WHERE SentAt IS NULL` |
| `Attempts`, `LastError` | relay diagnostics |

- **Writing**: an EF Core `SaveChangesInterceptor` collects domain events from tracked aggregates and dispatches them to in-module handlers before commit; handlers may add outbox rows with `Outbox.AddAsync(db, event, ct)`. Loops until no new events. Audit entries are written by the same interceptor. Everything commits in one transaction.
- **Write-time checks**: `Outbox.AddAsync` throws `ArgumentException` when the ordering key is empty or longer than 128 characters, or the payload is over 192 KB (one fixed limit everywhere: Service Bus Standard and the emulator take 256 KB per message, and the rest is headroom). The request fails and nothing commits, instead of a row the relay can never send stalling the module's outbox. An event that outgrows the limit should carry a reference to its data. Otherwise `AddAsync` takes the row's `SequenceNumber` from the sequence and adds it without saving.
- **Relaying**: `OutboxRelay` `BackgroundService` in the Worker, one loop per module. **Exactly one replica relays a given module at a time**, holding a SQL application lock (`sp_getapplock`, session-scoped) on `outbox-relay:<module>`; other replicas wait on the lock and take over if the holder dies. This preserves `SequenceNumber` order, which ordered subscriptions depend on. Polls every 1s (configurable), batch of 100, sends with `ServiceBusSender.SendMessagesAsync`, then sets `SentAt`.
- **Relay failures**: a failed batch records `Attempts` and `LastError` on its rows. The relay keeps the module's lock and waits the poll interval, doubling with each failure in a row up to 1 minute, and resets after a batch succeeds. (Letting go of the lock would let another replica retry at once.)
- **Crash between send and `SentAt` update** → row is resent. Harmless: Service Bus duplicate detection drops it within the window, and the consumer inbox catches anything later.
- **Cleanup**: scheduled job deletes sent rows older than 7 days.

## Service Bus topology
- Each module exposes its existing topic name as a constant in Contracts so consumers need no dependency on the publisher's persistence implementation.
- **One topic per module**: `orders`, `billing`, … The module is the only publisher to its topic.
- **One subscription per consuming module**: `orders/billing`, `orders/shipping`. A module's own subscription (`orders/orders`) carries its internal async work, so there is no separate queue type to manage.
- Each subscription uses the SQL filter `sys.Label IN (<subjects of the declared handlers>) AND (DeliverTo IS NULL OR DeliverTo = '<subscription name>')`. `sys.Label` is the broker SQL name for `ServiceBusMessage.Subject`. `DeliverTo` addresses a targeted copy (a replay or a delayed redelivery) to one subscription. [Microsoft Learn](https://learn.microsoft.com/en-us/azure/service-bus-messaging/service-bus-filter-examples#filter-on-system-properties)
- **Topic settings**: duplicate detection on (10-minute window).
- **Subscription settings**: `MaxDeliveryCount = 10`, lock duration 1 min, dead-lettering on filter evaluation errors, `RequiresSession` per the module's ordering choice.
- **Declared in the AppHost** with `AddServiceBusTopic` / `AddServiceBusSubscription(...).WithProperties(...)`, so the same topology is provisioned in Azure by `aspire deploy` and in the local emulator. Apps get data-plane roles only.
- `ModuleCatalog.All` supplies each module's validated `Messaging` declaration. The publisher lists its contracts and source-generated JSON metadata in `Publications`. The consumer lists its typed handlers on each subscription, with the source topic, subscription name and ordering choice. The AppHost derives filter subjects from those handlers. The API uses the metadata to write its outbox. The Worker uses it to dispatch to the declared handlers.
- **Composition checks** reject duplicate subjects, a consumer whose event type is missing from its source topic, a subscription without a handler, and multiple handlers for a subject in one module. Architecture rule 13 ([Testing](testing.md#layer-4--architecture-tests-starterarchitecturetests-archunitnet)) also checks that every concrete integration-event handler is declared.

## Ordering (opt-in)
- The publisher always sets `SessionId = OrderingKey` (the aggregate ID), so any consumer can opt in later without the publisher changing.
- An **ordered** subscription → `RequiresSession = true` and a `ServiceBusSessionProcessor`. Messages for one order are handled one at a time, in send order; different orders still run in parallel (`MaxConcurrentSessions`, default 8).
- Trade-off: on an ordered subscription, a message that keeps failing blocks later messages for **that same order** until it dead-letters.

## Message format (plain Service Bus properties)
- Body: JSON of the Contracts record (`OrderPlacedV1`).
- `MessageId` = outbox Id; `Subject` = `orders.order-placed.v1`; `ContentType` = `application/json`; `SessionId` = ordering key; `CorrelationId` = the originating request's trace ID (from the stored `traceparent`).
- Application properties: `traceparent`; `initiated-by` (actor `oid`); on targeted copies only (replays and delayed redeliveries), `DeliverTo` and `OriginalMessageId`; on delayed redeliveries only, `RedeliveryCount`. The PascalCase names are the ones SQL filters refer to.

## Consuming
- One processor per subscription in the Worker (Aspire `Aspire.Azure.Messaging.ServiceBus` client integration, managed identity).
- PeekLock, `AutoCompleteMessages = false`, `MaxConcurrentCalls` (or `MaxConcurrentSessions`) default 8, lock auto-renewal up to 5 min.
- Before dispatch, the processor sets `ICurrentActor` (Worker identity, on behalf of `initiated-by`) and `enduser.id` on the consumer span.
- Dispatcher: `Subject` → declared contract type → the consuming module's typed handler. The inbox identifies the handler by consuming module and subject, so renaming the handler preserves deduplication.
- **Inbox** in the consuming module's schema: `billing.InboxMessages(MessageId, Handler, ProcessedAt)`, PK `(MessageId, Handler)`. Key is `OriginalMessageId ?? MessageId`. Handler work + audit entry + inbox insert commit together. Duplicate key → already handled → just Complete.
- Handlers return a union: `union HandleResult(Handled, RetryLater, Poison)`. `RetryLater(Reason, After?)` can ask for a delay.
- **Settlement**: `SettlementPolicy` (pure, no Service Bus types) turns the dispatch outcome, or an exception that outlasted the in-process retries, into `union Settlement(Complete, ScheduleRedelivery, AbandonAfter, DeadLetter)`. `SubscriptionProcessors` only carries it out.

## Failure handling
| Situation | Unordered subscription | Ordered (session) subscription |
|---|---|---|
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
- **Alerting**: dead-lettered message count > 0 per subscription (see [Observability](observability.md)). No alert on redeliveries.

## Dead-letter replay job
- Manual-trigger Container Apps Job built from the Worker project: `job dlq-replay --subscription orders/billing [--subject …] [--since …] [--max 100] [--dry-run]`.
- For each dead-lettered message: sends a targeted copy (`TargetedCopy.For`, shared with delayed redelivery) to the topic with a **new** `MessageId`, `DeliverTo = billing`, `OriginalMessageId = <original>`, same body/Subject/SessionId/`initiated-by`, and **no** `RedeliveryCount`, so it gets the full redelivery schedule again; then completes the dead letter. Only the target subscription receives it.
- `--dry-run` lists what would be replayed without changing anything.
- Every replay is logged (job execution ID, counts per subject).
- Permissions: Service Bus Data Sender and Data Receiver on the namespace, like the Worker (Aspire assigns the roles at namespace scope).

## Scaling
- Worker keeps `minReplicas = 1` (the outbox relay must always run).
- KEDA `azure-servicebus` scale rule per subscription, authenticated with the Worker's managed identity.

## Long workflows
- A consumer that starts a Durable Task orchestration uses a deterministic instance ID (e.g. `fulfil-order-{orderId}`) **and** dedupe statuses `Pending, Running, Completed, Failed`, and treats `OrchestrationAlreadyExistsException` as handled, so a redelivered message can't start it twice. Without dedupe statuses a completed instance is restarted ([ADR 0022](../adr/0022-run-workflows-on-durable-task-scheduler.md)). Re-running a failed instance is a deliberate act (new ID or purge), never a side effect of redelivery.

## Event versioning
- Additive, optional fields: change the record in place.
- Breaking change: new type `OrderPlacedV2` with Subject `orders.order-placed.v2`; publish both until every consumer has moved, then retire V1.

## Local development & tests
- Service Bus emulator via `RunAsEmulator()`; topology from the same AppHost declaration. The emulator refuses a topic without subscriptions, so locally such a topic (a new module's) gets a `no-subscribers` subscription with the filter `1=0`; Azure keeps none.
- Tests (see [Testing](testing.md)) assert: place order → Billing inbox row; duplicate delivery handled once; poison → dead-lettered; replay → handled once by the target only; `RetryLater` → scheduled copies → handled once; redeliveries exhausted → `retries-exhausted` dead letter, and its replay starts the schedule again; `initiated-by` reaches the consumer's audit entry and span. The template's topology has no session subscription, so the ordered settlement path is covered by `SettlementPolicy`'s unit tests.

## Related decisions

- [ADR 0001: Commit business changes and message state together](../adr/0001-commit-business-changes-and-message-state-together.md)
- [ADR 0016: Test messaging against the Service Bus emulator](../adr/0016-test-messaging-against-the-service-bus-emulator.md)
- [ADR 0019: Scale the Worker with KEDA Service Bus rules and managed identity](../adr/0019-scale-the-worker-with-keda-and-managed-identity.md)
- [ADR 0022: Run long workflows on a private Durable Task Scheduler](../adr/0022-run-workflows-on-durable-task-scheduler.md)
- [ADR 0028: Build messaging on the Service Bus SDK, not MassTransit](../adr/0028-build-messaging-on-the-service-bus-sdk.md)
