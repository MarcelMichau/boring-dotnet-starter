# Commit business changes and message state together

Publishing commits the outbox row with the business change. Consuming commits the inbox row with handler changes. Only an inbox primary-key violation proves a duplicate. A concurrency conflict can follow a rollback, so the dispatcher requests redelivery. The inbox uses module and subject so renaming a handler cannot make an old event run again.

A session-owned SQL application lock allows one relay per module. A relay that loses the session stops so it cannot overlap a new lock holder. Both relay and audit paging order by timestamp and then ID because SQL Server’s GUID sort order does not preserve UUIDv7 chronology.

The relay sends the oldest prefix that fits. Premium can accept a large message individually when it cannot fit in a batch. The relay records successful sends even during shutdown. A crash between send and record leaves a duplicate for broker detection or the inbox. Idle polls suppress tracing. Only the lock holder reports module backlog, and batch spans link to the individual senders’ traces.

Replay uses a fresh broker ID and carries the first ID for inbox deduplication. A shared filter delivers the replay to its target subscription. The emulator limits duplicate detection to five minutes and requires a subscription, so a topic with no consumers gets a non-matching subscription locally.

See [messaging design](../design/design-messaging.md) and [S07](../spikes/results/S07-service-bus-emulator.md).
