# 0016. Test messaging against the Service Bus emulator

- **Status:** Accepted
- **Date:** 2026-12-02
- **Related:** [Messaging](../concepts/reliable-messaging.md), [Testing](../concepts/testing.md), [ADR 0001](0001-commit-business-changes-and-message-state-together.md), [ADR 0032](0032-use-one-duplicate-detection-window.md)

## Context

Local runs and system tests need Service Bus behaviour close enough to Azure to trust: SQL subscription filters, sessions, dead-lettering and duplicate detection. The topology should be declared once and used by both the emulator and Azure.

## Decision

- Run the Service Bus emulator through Aspire's `RunAsEmulator()`, with topology from the same AppHost declarations that provision Azure.
- Subscription SQL filters use `sys.Label` for `ServiceBusMessage.Subject`. An unqualified name refers to an application property.
- Aspire's rule model can't carry a SQL expression. The AppHost therefore adds the rules through the `WithConfiguration` callback for the emulator and `ConfigureInfrastructure` for Azure, sharing the same filter strings.
- The emulator refuses a topic without subscriptions, so locally such a topic gets a `no-subscribers` subscription with the filter `1=0`. Azure keeps none.

## Alternatives considered

- **Test anything the emulator lacks against the dev environment**, in a separate opt-in test category. Not needed: everything the design uses worked on the emulator.

## Consequences

- A predicate like `DeliverTo IS NULL` matches messages without that application property, which targeted copies and replays rely on.
- The emulator limits duplicate detection to five minutes.
- Rule application against Azure is confirmed by deploying, not by the emulator. The emulator accepted a filter written to the `$Default` rule, but Azure silently rejects writes to `$Default`. That left subscriptions with no rule and dropped every message. The AppHost uses a named rule, `subscription-filter`.

## Evidence

Spike S07 (2026-12-02), on Aspire 17.0.0, Azure.Messaging.ServiceBus 7.20.1 and emulator 2.0.1. One topic had two SQL-filtered subscriptions. A session processor received its messages in order and a regular receiver got only its own. Neither received a non-matching subject or a replay aimed at the other. A repeated `MessageId` was delivered once. An explicit dead-letter kept its reason, and a message abandoned past `MaxDeliveryCount` reached the DLQ as `MaxDeliveryCountExceeded`. Scheduled messages, which delayed redelivery uses, were verified on 2026-12-10. The `$Default` rule problem was found and fixed during the end-to-end Azure verification on 2026-12-08.

The spike code was in `spikes/S07-service-bus-emulator` up to commit `2129602`.
