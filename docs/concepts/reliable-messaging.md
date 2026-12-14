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

See the [delivery guarantees](../architecture/messaging.md#guarantees) and [transaction decision](../adr/0001-commit-business-changes-and-message-state-together.md).
