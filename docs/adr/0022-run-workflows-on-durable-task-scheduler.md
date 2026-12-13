# 0022. Run long workflows on a private Durable Task Scheduler

- **Status:** Accepted
- **Date:** 2026-12-03
- **Related:** [Messaging: long workflows](../architecture/messaging.md), [Environments](../architecture/environments.md), [ADR 0020](0020-zone-redundancy-in-prod.md)

## Context

Some business processes outlive one message handler. The template includes Durable Task Scheduler (DTS) behind the `--workflows` switch. It must run locally and in tests, use managed identity in Azure, and fit the private network. A redelivered message must never start a workflow twice.

## Decision

- Locally and in system tests, use Aspire's DTS emulator resource (`AddDurableTaskScheduler(...).RunAsEmulator()` with a task hub).
- In Azure, our own Bicep template creates the scheduler, task hub, role assignment and private endpoint. Aspire's integration is ignored in publish mode, and `Azure.Provisioning.DurableTask` is beta.
- The Worker reads `ConnectionStrings__<hub>` in both cases.
- DTS gets a private endpoint (group `scheduler`, zone `privatelink.durabletask.io`) with public network access disabled, in dev and prod.
- The Worker gets **Durable Task Data Contributor** on its task hub. It both starts and runs orchestrations.
- A consumer starts an orchestration with a deterministic instance ID, such as `fulfil-order-{orderId}`, and dedupe statuses `Pending, Running, Completed, Failed`. It treats `OrchestrationAlreadyExistsException` as handled.

## Alternatives considered

- **Leave DTS public with managed identity.** This was the earlier plan, before private endpoints were confirmed.
- **Default `--workflows` to off** until the integration was solid. Not needed.

## Consequences

- The narrower **Durable Task Worker** role can only execute orchestrations. Scheduling one fails with `PermissionDenied`.
- Without dedupe statuses, starting a completed instance's ID again restarts it. Retrying a failed instance is a deliberate act (a new ID or a purge), never a side effect of redelivery.
- Each environment has one more private endpoint, about US$7 a month.

## Evidence

Spike S13 (2026-12-03), on Aspire 17.0.0 and Microsoft.DurableTask 1.28.0, locally and in `southafricanorth`. The emulator ran under `aspire run`. In Azure, scheduling failed with the Worker role and succeeded with Data Contributor, and spans reached Application Insights. A second start of a completed ID restarted it until dedupe statuses made it throw `OrchestrationAlreadyExistsException`, on both the emulator and Azure. A private endpoint on a Consumption scheduler was auto-approved, and with public access disabled, calls from outside the VNet got 403. The end-to-end Azure verification on 2026-12-08 traced an order from the outbox through Service Bus and the Worker into DTS through its private endpoint.

The spike code was in `spikes/S12-dev-features` up to commit `2129602`.
