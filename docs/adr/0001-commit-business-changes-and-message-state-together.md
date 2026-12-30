# 0001. Commit business changes and message state together

- **Status:** Accepted
- **Date:** 2026-12-07, revised 2026-12-10
- **Related:** [Messaging](../concepts/reliable-messaging.md), [ADR 0016](0016-test-messaging-against-the-service-bus-emulator.md), [ADR 0028](0028-build-messaging-on-the-service-bus-sdk.md), [ADR 0031](0031-number-outbox-rows-with-ef-core-hilo.md) (changes how the sequence is read)

## Context

Modules exchange integration events through Azure Service Bus. A published event must never be lost or sent without its business change, and a consumed event must change state at most once, even when the broker delivers it more than once.

## Decision

**Transactions.** Publishing commits the outbox row with the business change. Consuming commits the inbox row with the handler's changes.

**Duplicates.** Only an inbox primary-key violation proves a duplicate. A concurrency conflict can follow a rollback, so the dispatcher requests redelivery instead. The inbox key uses the consuming module and the subject, so renaming a handler can't make an old event run again.

**One relay per module.** A session-owned SQL application lock allows one relay per module. A relay that loses its session stops, so it can't overlap a new lock holder.

**Send order.** The relay sends in `SequenceNumber` order. The number comes from a per-module SQL sequence when `Outbox.AddAsync` adds the row. That makes the order the order events were added in and, for one aggregate, commit order, whatever the writers' clocks say.

- It isn't an identity column, because EF Core inserts several rows into one table as a single `MERGE`, whose identity order SQL Server doesn't guarantee.
- The sequence is read with a plain command, because SQL Server doesn't allow `NEXT VALUE FOR` in the subquery `SqlQueryRaw` composes.
- Audit paging orders by timestamp and then ID, because SQL Server's GUID sort order doesn't preserve UUIDv7 chronology.

**Write-time limits.** `Outbox.AddAsync` rejects an ordering key longer than a `SessionId` (128 characters) or a payload over 192 KB. The request fails instead of the relay retrying a row it can never send. A failed relay batch keeps the module's lock and backs off, doubling to one minute, so another replica can't retry it at once.

**Relay behaviour.**

- The relay sends the oldest prefix that fits a batch. Premium can accept a large message on its own when it can't fit in a batch.
- The relay records successful sends even during shutdown. A crash between send and record leaves a duplicate for broker detection or the inbox.
- Idle polls suppress tracing. Only the lock holder reports module backlog, and batch spans link to the individual senders' traces.

**Failed messages.** A message that still fails after the in-process retries, or whose handler returns `RetryLater`, is redelivered later instead of abandoned. Abandoning redelivers at once, so a short outage would dead-letter everything.

- On an unordered subscription, the processor schedules a targeted copy and then completes the original. Scheduling first means a crash leaves a duplicate for the inbox, never a loss.
- An ordered subscription can't take a copy, which would overtake the aggregate's later messages. It holds the session for a bounded wait and then abandons.
- The settlement tag goes on the Service Bus SDK's processing span, because the dispatcher's span has ended by the time the message is settled.

**Replay.** A replay uses a fresh broker ID and carries the first ID for inbox deduplication. Replays and delayed redeliveries are the same targeted copy: a shared filter on `DeliverTo` delivers it to its target subscription only. A replay drops `RedeliveryCount`, so the message gets the full schedule again.

## Consequences

- Delivery is at least once, and handling is effectively once for handlers whose changes are in the module's database.
- Every module runs a relay, even one with no publications yet: it starts a sender, takes the SQL lock and polls. That cost grows with module count. Skipping the relay when a module declares no publications could strand rows left behind after the last declaration is removed, so it needs its own decision about draining and upgrades.
- The inbox grows without limit until a bounded inbox is needed ([ADR 0028](0028-build-messaging-on-the-service-bus-sdk.md)).
- The emulator limits duplicate detection to five minutes and requires a subscription, so a topic with no consumers gets a non-matching subscription locally ([ADR 0016](0016-test-messaging-against-the-service-bus-emulator.md)).
