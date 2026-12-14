# 0019. Scale the Worker with KEDA Service Bus rules and managed identity

- **Status:** Accepted
- **Date:** 2026-12-03
- **Related:** [Messaging](../concepts/reliable-messaging.md), [Environments: compute](../reference/environments.md#what-differs-in-sizing)

## Context

The Worker consumes every module's subscriptions and should scale with backlog. Scaling must use the Worker's managed identity, not a connection string.

## Decision

- The AppHost adds one `azure-servicebus` scale rule to the Worker for each subscription in the module catalog's messaging declarations. Each rule carries `namespace`, `topicName`, `subscriptionName`, `messageCount` and `identity`, the Worker's user-assigned identity.
- Aspire has no scale-rule API, so the rules are added through `PublishAsAzureContainerApp`, like the ingress IP rules.
- `messageCount` is an environment-profile value, 10 messages per replica by default. The Worker keeps at least one replica.

## Alternatives considered

- **CPU or memory scaling plus a fixed higher minimum.** Not needed, because identity-based KEDA rules work.

## Consequences

- The Worker's Service Bus Data Receiver role is enough for KEDA to read subscription counts.
- The `Replicas` metric's primary aggregation, Maximum, stays at 1 while the app scales. Dashboards and alerts on replicas use **Average**.
- After the backlog clears, the Worker scales in following KEDA's default 300-second cooldown.

## Evidence

Spike S10 (2026-12-03), on Aspire 17.0.0 and Azure.Provisioning.AppContainers 1.2.0. The published `worker.bicep` had `identity` on each rule and no secret. Under a 300-message backlog, the Worker went from 1 to 5 replicas in about 50 seconds and back to 1 after the backlog cleared. The end-to-end Azure verification on 2026-12-08 saw the generated Worker scale from 1 to 2 and back.

The spike code was in `spikes/S12-dev-features` up to commit `2129602`.
