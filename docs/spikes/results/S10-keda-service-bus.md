# S10 — KEDA Service Bus scale rules with managed identity

- **Date**: 2026-12-03
- **Outcome**: pass. The AppHost adds one `azure-servicebus` rule per subscription, authenticated with the Worker's user-assigned identity. The Worker scaled out under a backlog and back in when the backlog cleared.
- **Versions**: .NET SDK 11.0.100, Aspire 17.0.0, Azure.Provisioning.AppContainers 1.2.0 (through Aspire), Azure.Messaging.ServiceBus 7.20.2
- **Where**: `rg-spike-12` (`southafricanorth`, approved), shared with S12, S13 and S15. The Container Apps environment was Consumption-only and not VNet-integrated; scale rules don't depend on the network shape.

## What was tested

[spikes/S12-dev-features](../../../spikes/S12-dev-features/):
- **The Worker:** two slow processors on the subscriptions `events/a` and `events/b`, each handling one message per 3 seconds. Min 1 replica, max 5.
- **Its scale rules,** added with `PublishAsAzureContainerApp`. Per subscription:
  - `type: azure-servicebus`;
  - metadata `namespace` (the namespace's name output), `topicName` and `subscriptionName`;
  - `messageCount: 10`;
  - `identity`: the Worker identity's resource ID.
- **Load:** a manual job sends 300 messages.

## Evidence

- **Generated Bicep.** `ContainerAppCustomScaleRule.Identity` exists in Azure.Provisioning.AppContainers 1.2.0. The published `worker.bicep` has `identity: worker_identity_outputs_id` on each rule, with no secret or connection string.
- **Scale-out.** The sender's execution ran 11:38:10–11:38:50 UTC.
  - The replica count (`az containerapp replica list`) went from 1 to 5 by 11:39:06, about 50 seconds after the first messages.
  - The `Replicas` metric (Average) showed 5 from 11:40 to 11:46, 4 at 11:47, and 1 from 11:48. That is scale-in after the backlog cleared plus KEDA's default 300-second cooldown.
- **Identity.** The Worker's identity holds only Azure Service Bus Data Receiver on the namespace. KEDA read the subscription counts with it, with no other role.
- **Metric aggregation.** The `Replicas` metric's primary aggregation is Maximum, but Maximum stayed at 1 the whole time. Average (and Total over two samples per minute) showed the real count. Dashboards and alerts on replicas must use Average.

## Surprises / differences from the design docs

None for the scale rule itself. Aspire has no scale-rule API, so the rules go through `PublishAsAzureContainerApp`, like the ingress IP rules (gap filled).

## Proposed design changes (approved 2026-12-03, applied)

None. Phase 6 builds the rules from each module's `MessagingDescription`, one per subscription, on the Worker only. The design names no backlog target, so `messageCount` becomes a profile value, 10 messages per replica by default.

## Cleanup done

See the S12 result (shared resource group `rg-spike-12`).
