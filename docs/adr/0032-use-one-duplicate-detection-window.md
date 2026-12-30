# 0032. Use one duplicate detection window locally and in Azure

- **Status:** Accepted
- **Date:** 2026-12-30
- **Related:** [Messaging](../reference/messaging.md), [ADR 0001](0001-commit-business-changes-and-message-state-together.md), [ADR 0016](0016-test-messaging-against-the-service-bus-emulator.md)

## Context

Topics detected duplicates for 10 minutes in Azure. The Service Bus emulator allows at most 5, so the AppHost rewrote the value in the emulator's JSON configuration. The same callback also built the whole `no-subscribers` subscription as JSON.

Broker detection is only the first defence. It drops a row resent after a crash between sending and recording. The consumer inbox catches any later duplicate, whatever the window.

## Decision

- Set the window to 5 minutes in the AppHost model, for the emulator and Azure alike.
- Declare the `no-subscribers` subscription with `AddServiceBusSubscription`, in run mode only. Azure still has none.
- Keep the configuration callback for SQL filters only, because Aspire's rule model can't carry them ([microsoft/aspire#11708](https://github.com/microsoft/aspire/issues/11708)).

## Alternatives considered

- **Keep 10 minutes in Azure and 5 locally.** It needs a condition on the run mode and gains nothing the inbox doesn't already provide.

## Consequences

- A row resent more than 5 minutes after it was first sent reaches the consumer, whose inbox discards it.
- Service Bus lets the window change on an existing topic, so the next deploy updates it in place. Microsoft recommends [keeping the window as small as possible](https://learn.microsoft.com/en-us/azure/service-bus-messaging/duplicate-detection#duplicate-detection-window-size) for throughput.

## Evidence

On Aspire 17.0.2, the emulator starts with a topic that has only the `no-subscribers` subscription, and the system tests pass, including duplicate delivery and dead-letter replay. The change to an existing topic in Azure rests on [the documentation](https://learn.microsoft.com/en-us/azure/service-bus-messaging/enable-duplicate-detection) and hasn't been tried on a deployed environment.
