# Integration events: the template vs MassTransit

Researched 2026-12-09 against starter `d488c3a` and the current MassTransit docs (v9.x, `masstransit.massient.com`). MassTransit stays out of the template (`decisions.md`: no commercial-licence packages). This note asks two questions. Where does the template's own outbox, inbox and dispatcher fall short? Which MassTransit patterns are worth copying in a few lines?

Code under review: `template/content/boring/src/BuildingBlocks/Starter.Messaging/` (about 1,300 lines) and `docs/design/design-messaging.md`.

## Outcome

Items 1–4 of "Worth borrowing" were approved and built on 2026-12-10 as phase 7c (`docs/build/phase-7c-messaging-robustness.md`), with `design-messaging.md` reworked. Two differences from this note: the sequence number comes from a SQL `SEQUENCE` read when each row is added, not an `IDENTITY` column (EF's multi-row `MERGE` doesn't guarantee identity order); and `ReplayTo` was renamed `DeliverTo`. Item 5 (a bounded inbox) is deferred.

## Summary

The template already gives the same core guarantees as MassTransit's transactional bus outbox plus consumer outbox on Azure Service Bus:

- At-least-once delivery.
- Effectively-once handling: the inbox row commits in the same transaction as the handler's change.
- One relay at a time per module, so rows go out in order.
- Duplicate detection on the topic.
- Opt-in ordering through Service Bus sessions.
- Trace propagation, metrics and dead-letter replay.

In a few places it is stricter or simpler than MassTransit: topology is declared in the AppHost rather than created at runtime, handlers return a union outcome instead of throwing, and nothing is found by scanning.

What it lacks is mostly about **failure over time**, not happy-path correctness:

1. **No delayed redelivery.** Retries happen within seconds of each other, so an outage of a few minutes sends messages to the DLQ.
2. **One row that can never be sent blocks the module's whole outbox.** Nothing stops such a row at write time. There's one concrete latent case: `OrderingKey` allows 200 characters, but `SessionId` allows 128.
3. **Send order depends on app-server clocks.** `OccurredAt` comes from the writing replica, so clock skew between API replicas can reorder one aggregate's events.
4. **The inbox grows without limit.** This was a deliberate choice in phase 6, but MassTransit shows a bounded alternative.

Each of these has a small fix borrowed from MassTransit (see "Worth borrowing"). Sagas, request/response, routing slips, the middleware pipeline, polymorphic routing and auto-topology aren't worth borrowing: Durable Task Scheduler, the modular monolith's in-process contracts or the AppHost already cover them.

## Side by side

| Concern | Template | MassTransit (EF Core outbox, Service Bus) |
|---|---|---|
| Write side | `Outbox.Add(db, event)` adds a row to the module's `DbContext`, usually from a domain-event handler (`OrderPlacedPublisher`) | Bus Outbox: scoped `IPublishEndpoint` / `IScopedBusOutbox<TDbContext>` writes to `OutboxMessage` on `SaveChanges` |
| Tables | `OutboxMessages`, `InboxMessages` per module schema | `OutboxMessage`, `OutboxState`, `InboxState` per `DbContext` |
| Send order | `ORDER BY OccurredAt, Id` (app clock, then Guid v7) | `SequenceNumber` (database identity) |
| Single sender | `sp_getapplock` per module, session-owned, checked before each poll | Row locks on `OutboxState` (serialisable by default); `ConcurrentDeliveryLimit = 1` keeps order |
| Polling | 1 s idle poll, batch of 100, size-aware `ServiceBusMessageBatch` | `QueryDelay` when idle, none while busy; `QueryMessageLimit`, `MessageDeliveryLimit` |
| Relay failure | Records `Attempts`/`LastError`, waits `RelayPollInterval` (1 s), retries the same rows forever | `ConfigureDeliveryRetry(Intervals(...))` backs off per outbox (v9.2.1+) |
| Outbox cleanup | Daily job deletes rows sent more than 7 days ago | Delivered messages removed by the delivery service |
| Inbox key | `(OriginalMessageId ?? MessageId, "{module}.{subject}")` | `(MessageId, ConsumerId)` per endpoint |
| Concurrent duplicates | Both run the handler; one loses on the inbox primary key at commit (`IntegrationEventDispatcher.CommitAsync`) | The `InboxState` row is locked first, so the second waits and then skips |
| Inbox cleanup | None (replays keep the original ID; phase 6) | Hosted service removes rows after `DuplicateDetectionWindow` |
| Publishing from a consumer | Domain events → interceptor → outbox rows, in the same transaction as the inbox row; relayed by polling | Consumer outbox: stored, then sent right after the consumer finishes, before the ack |
| Immediate retry | Polly, 3 tries, exponential backoff with jitter, then abandon | `UseMessageRetry` (immediate/interval/exponential), with `Handle<T>`/`Ignore<T>` exception filters |
| Delayed retry | None: abandon → instant redelivery, `MaxDeliveryCount = 10` → DLQ | `UseDelayedRedelivery(Intervals(5m, 15m, 30m))` (scheduled delivery on Service Bus); `context.Redeliver(delay)` |
| Expected failures | `union HandleResult(Handled, RetryLater, Poison)` | Exceptions, plus `Fault<T>` events and `_error` queues |
| Topology | Declared from module descriptions in the AppHost; SQL filter per subscription | Created at runtime by convention, or configured |
| Ordering | Sessions per subscription, `SessionId = OrderingKey` | Sessions or `UsePartitioner` in process |
| Replay | `job dlq-replay`: copy with `ReplayTo` + `OriginalMessageId`; the filter targets one subscription | Move from `_error` (or the DLQ) back to the queue; tooling outside the core library |
| Long-running work | Durable Task Scheduler with deterministic instance IDs | Saga state machines, routing slips, job consumers |
| Observability | Spans (producer links to each row's trace), `handled`/`relayed` counters, backlog gauges | OTel spans and metrics built in |
| Tests | Fabricated `IncomingMessage` through the real dispatcher; system tests on the emulator | `ITestHarness` in memory (`Published<T>`, `Consumed<T>`) |

## Limitations, in order of impact

### 1. No delayed redelivery

`SubscriptionProcessors.HandleAsync` tries three times in about a second, then abandons. Service Bus makes an abandoned message visible again immediately, so ten deliveries × three tries happen within seconds or a minute. A dependency that's down for five minutes (a SQL failover, a throttled downstream API, a deploy of another service) dead-letters every message that arrives during the outage. Recovery is then manual: alert, then `job dlq-replay`. `RetryLater` has the same problem. A handler that knows "not yet" (say, a referenced entity hasn't arrived) can't ask to come back in a minute.

MassTransit separates **retry**, which keeps the delivery and works in seconds, from **redelivery**: the message goes back to the broker for a later attempt, minutes later, through Service Bus scheduled delivery.

### 2. One row that can never be sent wedges the module's outbox

The relay sends strictly in order and retries the same oldest rows forever. That's right for transient broker errors. But if a row can *never* be sent, every later event of that module stops. The `starter.outbox.oldest_pending_age` alert fires, and an operator has to fix or delete the row by hand. No runbook covers this yet. Ways it can happen:

- **`OrderingKey` longer than 128 characters.** The column allows 200 (`MessagingModel.AddOutbox`), but `ServiceBusMessage.SessionId` rejects more than 128. `ToServiceBusMessage` throws inside the relay's `try`, so the row is retried forever. This is a latent bug today.
- **A payload larger than the namespace's maximum message size** (256 KB on Standard). The batch code already sends a too-large first message alone, which helps on Premium, but on Standard that single send still fails.

MassTransit doesn't validate at write time either. Its answers are claim-check (`MessageData`) and an `ExpirationTime` per message. The cheap lesson: **reject a message that can never be sent when it's written**, so the API request fails and nothing commits. Don't let it fail later in the Worker.

### 3. Send order depends on app-server clocks

`OccurredAt` is `clock.GetUtcNow()` on the replica that calls `Outbox.Add`, before `SaveChanges`. Suppose two requests for the same order land on different API replicas. The second commits after the first (row versions make sure of that), but its replica's clock runs 50 ms behind. The second event then gets the earlier `OccurredAt`, and the relay sends it first. An ordered subscription sees the events in the wrong order. The window is small: concurrent writes to one aggregate, plus skew. But ordered subscriptions exist precisely to rule this out.

MassTransit orders by `SequenceNumber`, a database identity. An identity value is assigned at insert time, inside the transaction. For one aggregate, row-version conflicts force the second write to insert after the first commits, so its sequence number is higher.

### 4. The inbox grows without limit

This was a deliberate choice (`phase-6-azure-features.md`). Deleting old inbox rows would let a late replay be handled twice, because a replay keeps its original ID. The cost is one small row per handled message, forever, in every consuming module. MassTransit expires inbox rows after `DuplicateDetectionWindow` and accepts that a much later copy could run again.

### 5. Smaller gaps (acceptable as they are)

- **Concurrent duplicates both run the handler.** Only the commit is guarded. That's fine for database-only work. A handler with side effects outside the database (HTTP calls, emails) can repeat them. The Durable Task case is already covered by deterministic instance IDs and dedupe statuses. MassTransit locks the inbox row first, but that costs a transaction held across the handler.
- **Every exception counts as transient.** A deterministic bug (`NullReferenceException`) burns 30 attempts before reaching the DLQ. MassTransit's `Ignore<T>` filters would dead-letter it at once. This is a settled decision in `design-messaging.md`, and the only cost is wasted work.
- **Events from consumers wait for the next poll** (up to 1 s), where MassTransit sends them right after the consumer finishes. API-written events wait the same way. That's acceptable.
- **No `Fault<T>` events.** Publishers don't learn about consumer failures. The DLQ alert and replay cover the operational need, and in a modular monolith a failure is usually better modelled as an explicit event.

## Worth borrowing

Ranked by value for the code it costs. Items 1–3 stay inside the current design. Items 4 and 5 change written decisions, so they need approval before anyone edits `docs/design/`.

### 1. Validate at write time (small; fixes a latent bug)

In `Outbox.Add`, reject a row the relay could never send:

- `OrderingKey.Length <= 128`, and shrink the column to 128 (needs a migration in Orders and in the module template).
- UTF-8 payload size at or below a `Messaging:MaxMessageBytes` setting, defaulting to 256 KB minus headroom for properties. Premium deployments can raise it.

The request then fails inside its own transaction with a clear exception. Pair this with a short runbook entry for `oldest_pending_age`: how to find the stuck row (`LastError`) and how to fix or remove it.

### 2. Delayed redelivery, reusing the replay copy (medium; biggest operational win)

This is MassTransit's redelivery idea, built from parts the template already has. `DeadLetterReplay.Copy` already makes a copy that only one subscription receives (`ReplayTo` plus the SQL filter) and that keeps its inbox key (`OriginalMessageId`). Delayed redelivery is the same copy, scheduled:

- **Unordered subscriptions:** after in-process retries are used up, or on `RetryLater`, call `sender.ScheduleMessageAsync(Copy(message, subscription), now + interval)`. Add a `redelivery-count` property so the next attempt can pick the next interval. Then complete the original. Example intervals: 1, 5 and 15 minutes. Once they're used up, dead-letter as today. The send and the complete aren't atomic. If the process crashes in between, you get a duplicate copy, which the inbox absorbs.
- **Ordered subscriptions:** a scheduled copy would jump the queue for that session, so keep abandoning. Optionally wait (`Task.Delay` by `DeliveryCount`, capped well under the 5-minute lock renewal) before abandoning, so ten deliveries are spread over a few minutes.
- Optionally let `RetryLater` carry a delay: `RetryLater(string Reason, TimeSpan? After = null)`. That's MassTransit's `context.Redeliver(delay)`.

Costs: about 60 lines in `SubscriptionProcessors`, a `MessagingOptions.RedeliveryIntervals` setting, the Worker needs sender rights on every topic it consumes from (it already relays every module's topic), and tests on the emulator (which supports scheduled messages).

This changes the "Failure handling" table in `design-messaging.md`, but not its intent: transient failures still end in the DLQ, just later.

### 3. Back off on relay failure (tiny)

The relay retries every second while Service Bus is down or a row is stuck. Copy `ConfigureDeliveryRetry`: grow the post-failure delay exponentially (1 s doubling to about 1 min) and reset it after a successful batch. This cuts log noise and throttling during an outage and costs nothing in normal operation.

### 4. Order by a database sequence (small schema change; needs approval)

Add `SequenceNumber bigint IDENTITY` to `OutboxMessages` and relay `ORDER BY SequenceNumber`. Make the unsent index `(SequenceNumber) WHERE SentAt IS NULL`. Keep `Id` (Guid v7) as the `MessageId` and `OccurredAt` for diagnostics and cleanup. This removes the clock-skew window for each aggregate. Identity gives no total order across transactions that don't conflict, but those events have no ordering requirement between them anyway.

`design-messaging.md` says rows are sent in "Id (= write) order", and phase 2/3 settled on `(OccurredAt, Id)`. This would change that.

### 5. A bounded inbox (optional; needs approval)

MassTransit's `DuplicateDetectionWindow`, made safe for replays:

- Delete inbox rows older than a retention period (say 90 days) in the existing cleanup job.
- Make `job dlq-replay` refuse dead letters whose original `EnqueuedTime` is older than that retention, unless an explicit `--force` is given. Then a late replay can't slip past a deleted inbox row unnoticed.

This only matters for high-volume consumers. Leave it out until a module needs it, but record it as the known way out.

### Not worth borrowing

| MassTransit feature | Why not |
|---|---|
| Saga state machines, routing slips, job consumers | Durable Task Scheduler covers long workflows (`design-messaging.md`, "Long workflows") |
| Request/response | Modules call each other in process through contracts; messaging is for events only |
| Middleware/filter pipeline | One dispatcher with explicit steps is easier to read; actor, inbox and telemetry are its only cross-cutting concerns |
| Polymorphic message types, message-type URNs | `Subject` + versioned contract types (`OrderPlacedV1`) are simpler and readable on the broker |
| Runtime topology creation | Declaring topology in the AppHost provisions it as IaC with data-plane-only roles, which is better for Azure |
| In-memory outbox | The transactional outbox already covers it; one mechanism is enough |
| Locking the inbox row before handling | Holds a transaction across the handler; commit-time detection is enough for database-only handlers |
| `Fault<T>` events, `_error` queues | The DLQ, the alert and the targeted replay already cover operations |
| Claim-check (`MessageData`) | Add it only if a real event outgrows 256 KB; write-time validation (item 1) surfaces that first |
| Kill switch / circuit breaker | Delayed redelivery (item 2) removes most of the reason for it |
| In-memory test harness | Tests already drive the real dispatcher with fabricated messages and run against the emulator. At most, add a small helper that asserts the outbox rows a test wrote |

## Sources

- MassTransit outbox configuration (bus/consumer outbox options, `DuplicateDetectionWindow`, `QueryDelay`, `ConcurrentDeliveryLimit`, `ConfigureDeliveryRetry` v9.2.1+, `IScopedBusOutbox<T>`): https://masstransit.massient.com/configuration/middleware/outbox
- MassTransit outbox concepts (locking `InboxState`, ordered delivery through `OutboxState`, retry vs redelivery vs outbox): https://masstransit.massient.com/concepts/outbox
- MassTransit redelivery (`UseDelayedRedelivery`, `context.Redeliver`, inbox identity of explicit redeliveries): https://masstransit.massient.com/configuration/middleware/redelivery
- MassTransit EF `OutboxMessage` entity (`SequenceNumber`, `EnqueueTime`, `ExpirationTime`): https://github.com/MassTransit/MassTransit/blob/develop/src/Persistence/MassTransit.EntityFrameworkCoreIntegration/EntityFrameworkCoreIntegration/OutboxMessage.cs
- Service Bus quotas ("Maximum size of a message session ID: 128", all tiers): https://learn.microsoft.com/azure/service-bus-messaging/service-bus-quotas
- Not checked here: scheduled messages in the Service Bus emulator. Check this before building item 2.
