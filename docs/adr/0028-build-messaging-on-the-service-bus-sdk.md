# 0028. Build messaging on the Service Bus SDK, not MassTransit

- **Status:** Accepted
- **Date:** 2026-12-10
- **Related:** [Messaging](../concepts/reliable-messaging.md), [ADR 0001](0001-commit-business-changes-and-message-state-together.md), [ADR 0016](0016-test-messaging-against-the-service-bus-emulator.md)

## Context

MassTransit is the usual .NET answer to a transactional outbox, inbox and retries over Azure Service Bus, but it is commercially licensed. The template builds its own outbox, inbox and dispatcher on `Azure.Messaging.ServiceBus` and EF Core, about 1,300 lines in `Starter.Messaging`. A comparison on 2026-12-09 asked where that code falls short of MassTransit and which patterns are worth copying.

## Decision

Keep the in-house messaging. It gives the same core guarantees as MassTransit's bus outbox and consumer outbox:

- at-least-once delivery;
- effectively-once handling, because the inbox row commits with the handler's change;
- one relay per module;
- duplicate detection;
- opt-in ordering through sessions;
- trace propagation and dead-letter replay.

Borrow four patterns, all built on 2026-12-10:

1. **Validate at write time.** `Outbox.AddAsync` rejects an ordering key over 128 characters (the `SessionId` limit) or a payload over 192 KB, so one unsendable row can't wedge a module's outbox.
2. **Delayed redelivery.** A failing message on an unordered subscription is redelivered as a scheduled targeted copy after 1, 5 and 15 minutes, then dead-lettered. Ordered subscriptions hold the session for up to 60 seconds, then abandon.
3. **Relay backoff.** A failed batch keeps the module's lock and backs off, doubling to one minute.
4. **Send in database sequence order.** Rows are sent in the order of a per-module SQL `SEQUENCE` value taken when the row is added, not the writers' clocks.

## Alternatives considered

- **MassTransit.** Excluded by the no-commercial-licence rule.
- **An `IDENTITY` column for send order.** EF Core inserts several rows into one table as one `MERGE`, and SQL Server doesn't guarantee identity order there.
- **A bounded inbox**, deleting rows after a retention period, with replay refusing older dead letters unless forced. Deferred until a high-volume consumer needs it. This is the known way out of an ever-growing inbox.
- **Not borrowed:** sagas and routing slips (Durable Task Scheduler covers them), request/response (modules call each other in process), a middleware pipeline, polymorphic routing, runtime topology creation, inbox row locking, `Fault<T>` events and `_error` queues, claim-check and an in-memory test harness.

## Consequences

- Before this change, abandoning a failed message made it available again at once, so a short outage sent everything to the DLQ. Delayed redelivery uses scheduled messages, which the emulator supports.
- The inbox grows without limit until a bounded inbox is needed.
- Settlement decisions live in a pure `SettlementPolicy` that the processors carry out, counted by `starter.messaging.settled`.

## Evidence

A comparison against MassTransit v9.x documentation on 2026-12-09. It ranked the gaps by impact: no delayed redelivery, an unsendable row wedging the outbox, clock-dependent send order and an unbounded inbox. Items 1 to 4 were approved and built on 2026-12-10, with `ReplayTo` renamed `DeliverTo`.
