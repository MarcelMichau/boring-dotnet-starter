# S13 — Durable Task Scheduler: emulator, managed identity, private endpoints

- **Date**: 2026-12-03
- **Outcome**: pass, with three findings that change the design:
  - DTS supports private endpoints, even on the Consumption SKU;
  - the Worker needs Durable Task Data Contributor, because Durable Task Worker can't schedule orchestrations;
  - a deterministic instance ID needs dedupe statuses to stop a second start.
- **Versions**:
  - .NET SDK 11.0.100, Aspire 17.0.0;
  - `Aspire.Hosting.Azure.Functions` 17.0.0 (DTS hosting, experimental `ASPIREDURABLETASK001`);
  - `Microsoft.DurableTask.Worker.AzureManaged` / `Client.AzureManaged` 1.28.0;
  - DTS ARM API 2025-11-01 and 2026-02-01.
- **Where**: locally; and in Azure, in `rg-spike-12` (`southafricanorth`, approved), shared with S10, S12 and S15.

## What was tested

[spikes/S12-dev-features](../../../spikes/S12-dev-features/) has a Worker that does two things:
- it hosts `HelloOrchestration` (one activity);
- every minute it schedules an instance with the deterministic ID `hello-<yyyyMMddHHmm>`, waits for it, and then starts the same ID again to simulate a redelivered message.

The two environments were set up like this:
- **Locally:** `AddDurableTaskScheduler("scheduler").RunAsEmulator()` with `AddTaskHub("hub")`, referenced by the Worker.
- **In Azure:**
  - a Bicep template for `Microsoft.DurableTask/schedulers` (Consumption) and its task hub, with a role assignment for the Worker's user-assigned identity;
  - the connection string `Endpoint=<endpoint>;Authentication=ManagedIdentity;ClientID=<client id>;TaskHub=hub`;
  - afterwards, a private endpoint and `publicNetworkAccess` were tried by hand.

## Evidence

- **Aspire's integration is emulator-only for Azure.**
  - `AddDurableTaskScheduler` lives in `Aspire.Hosting.Azure.Functions` and is marked experimental.
  - In publish mode the resource is ignored (`ManifestPublishingCallbackAnnotation.Ignore`), so no Bicep is generated. `RunAsExisting` only applies outside publish mode.
  - The Azure scheduler, task hub and role assignment therefore come from our own Bicep. `Azure.Provisioning.DurableTask` is only 1.0.0-beta.1.
- **Emulator:**
  - The emulator container started under `aspire run`, and the Worker connected through the `ConnectionStrings__hub` reference (`Endpoint=http://…;Authentication=None;TaskHub=hub`).
  - The orchestration completed.
  - The task hub resource links the emulator's dashboard.
- **Azure, managed identity:**
  - With the **Durable Task Worker** role (`80d0d6b0-…`), the worker's streaming connection opened, but every `ScheduleNewOrchestrationInstanceAsync` failed: `PermissionDenied: The token is not authorized to perform the requested action`. That role only grants `orchestrations/execute/action`.
  - With **Durable Task Data Contributor** (`0ad04412-…`) on the task hub, scheduling and execution succeeded (`hello-202612031137 finished Completed`).
  - Spans arrived in Application Insights: `create_orchestration:HelloOrchestration` (dependency), plus `orchestration:HelloOrchestration` and `activity:SayHello` (requests).
- **Deterministic IDs:**
  - On both the emulator and Azure, starting a *completed* instance's ID again **restarts it**. The second run completed with the new input, `"hello again"`.
  - With `new StartOrchestrationOptions(id).WithDedupeStatuses(Pending, Running, Completed, Failed)`, the second start throws `OrchestrationAlreadyExistsException` ("An Orchestration instance with the status 'Completed' already exists"). This happened on the emulator and in Azure alike.
- **Private endpoints:**
  - The 2026-02-01 API lists the private-link group `scheduler`, with the zone `privatelink.durabletask.io`.
  - A private endpoint on the **Consumption** scheduler was created and auto-approved, with `10.30.0.4` for the scheduler's FQDN.
  - With `publicNetworkAccess: Disabled`, the Worker (not in a VNet) got `PermissionDenied: Bad gRPC response. HTTP status code: 403` on every call. Setting it back to `Enabled` restored them.
  - Private-only access works and is enforced.
- **Prices** (Azure retail API, `southafricanorth`):
  - Dedicated is US$1.00 per capacity unit per hour, about US$730 a month;
  - Consumption is billed per action, with up to 500 actions per second.
  - S11 checks Dedicated's zone redundancy.

## Surprises / differences from the design docs

- `design-environments.md` lists DTS among the services that stay public, pending this spike. It doesn't have to: a private endpoint works on both SKUs.
- `design-environments.md` gives the Worker no DTS role. "Worker" sounds right but can't start orchestrations, and the Worker both starts and runs them.
- `design-messaging.md`: "a deterministic instance ID … so a redelivered message can't start it twice" holds only while the first instance is pending or running. Once it has completed, the SDK's default reuse policy starts it again.
- Aspire doesn't provision DTS in Azure, so `Infrastructure/Workflows.cs` needs a Bicep template like the Entra ones.

## Proposed design changes (approved 2026-12-03, applied)

1. **Durable Task Scheduler gets a private endpoint in dev and prod**, with public network access disabled and a `privatelink.durabletask.io` zone. It is removed from the "still public" list in `design-environments.md`. Cost: one more private endpoint per environment, about US$7 a month.
2. **Identity:** the Worker gets **Durable Task Data Contributor** on its task hub (`design-environments.md`, "Identity & access").
3. **`design-messaging.md`, "Long workflows":** a consumer starts an orchestration with a deterministic ID *and* dedupe statuses `Pending, Running, Completed, Failed`, and treats `OrchestrationAlreadyExistsException` as handled. Retrying a failed instance becomes a deliberate act (a new ID or a purge), never a side effect of redelivery.
4. **`design-environments.md`, Infrastructure/Workflows.cs:** locally, Aspire's emulator resource; in Azure, a Bicep template for the scheduler, the task hub, the role assignment and the private endpoint (gap filled: Aspire's DTS integration doesn't publish). The Worker reads the connection string from `ConnectionStrings__<hub>` in both cases.
5. The prod SKU (Dedicated vs Consumption) follows S11.

## Cleanup done

The private endpoint and its VNet (`pe-vnet`) were created by hand in `rg-spike-12`. They are deleted with the resource group (see the S12 result).
