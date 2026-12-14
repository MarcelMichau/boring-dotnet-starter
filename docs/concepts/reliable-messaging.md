---
description: Follow an order from a SQL transaction through Service Bus to a consumer.
---
# Reliable messaging

An order can be saved just as the network fails. How does the next module find out about it? Orders records the event in SQL alongside the order. The Worker can then deliver it when the broker is available.

## Publishing an event

The API writes the order and an outbox row in one transaction. Either both survive or neither does. The Worker reads the outbox and sends the event to the Orders topic on Azure Service Bus.

```mermaid Message delivery from the Orders API through SQL and Service Bus to the consumer inbox
flowchart TD
    A[Orders API] -->|One transaction| B[Order and outbox]
    B --> C[Worker]
    C --> D[Service Bus]
    D --> E[Consumer inbox and business change]
```

A successful API response tells you the order was committed. A subscriber may still be processing it.

## Receiving a duplicate

Suppose the Worker sends the event and stops before it can mark the outbox row as sent. On restart it may send the same event again.

The consumer records delivery in its inbox in the same SQL transaction as its business change. A second delivery of the same message to that consumer can then be recognised and skipped. External calls need their own protection against duplicate effects.

## Investigating delays

Check whether the outbox still holds the event, then inspect the subscription and its dead-letter queue. Each step narrows down where delivery stopped.

See [messaging topology](../reference/messaging.md) for message properties and [delivery failures](../reference/delivery.md) for retries and replay.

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

Billing is an example subscriber. The default template ships Orders only.

```text
API request
  └─ PlaceOrderHandler: order = Order.Place(...)        // aggregate raises OrderPlaced (domain event)
     └─ db.SaveChangesAsync()
        ├─ interceptor dispatches OrderPlaced to in-module handlers
        │    └─ OrderPlacedPublisher maps it to Contracts.OrderPlacedV1
        │       and adds an OutboxMessage (with InitiatedBy = caller's oid) to the same DbContext
        ├─ interceptor writes the AuditEntry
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

## Related decisions

- [ADR 0001: Commit business changes and message state together](../adr/0001-commit-business-changes-and-message-state-together.md)
- [ADR 0016: Test messaging against the Service Bus emulator](../adr/0016-test-messaging-against-the-service-bus-emulator.md)
- [ADR 0019: Scale the Worker with KEDA Service Bus rules and managed identity](../adr/0019-scale-the-worker-with-keda-and-managed-identity.md)
- [ADR 0022: Run long workflows on a private Durable Task Scheduler](../adr/0022-run-workflows-on-durable-task-scheduler.md)
- [ADR 0028: Build messaging on the Service Bus SDK, not MassTransit](../adr/0028-build-messaging-on-the-service-bus-sdk.md)
