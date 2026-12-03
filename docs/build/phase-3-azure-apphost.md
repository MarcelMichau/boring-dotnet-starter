# Phase 3 — Azure AppHost and messaging

The AppHost composes the local, dev and prod profiles. Locally it runs SQL Server, Redis and the Service Bus emulator. Azure uses Container Apps workload profiles, a custom VNet, and private endpoints for SQL, Redis, App Configuration and Key Vault. Prod adds the Service Bus private endpoint and an internal Container Apps environment. Dev keeps the Service Bus and App Configuration exceptions from the environment design and limits API ingress with `Parameters__dev_allowed_ips`.

- Entra registration Bicep derives scopes and roles from the module permission constants. Dev adds the Scalar SPA and a second Bicep module to preauthorize it. OpenAPI and Scalar use authorization code with PKCE when a docs client is configured. Local Scalar accepts a bearer token.
- The migration identity uses Aspire's in-VNet Azure SQL deployment script. Aspire infers database ownership from direct compute references, including connection expressions in environment values. The Container Apps templates bind the API and Worker connection strings after that inference. Their database users belong to a SQL runtime role with schema DML permissions and an explicit audit-table `DENY UPDATE, DELETE`. Forward migrations install the grants for databases with the Phase 2 migrations already applied. The manual Container Apps Job and `run-migrations` pipeline step gate both app revisions. [Aspire SQL hosting integration](https://aspire.dev/integrations/cloud/azure/azure-sql-database/azure-sql-database-host/), [Aspire 17 role inference](https://github.com/microsoft/aspire/blob/v17.0.0/src/Aspire.Hosting.Azure/AzureResourcePreparer.cs)
- API and Worker read feature flags through the App Configuration provider. API refresh is request-driven and the Worker refreshes on a timer. Redis provides HybridCache's distributed tier. Azure Monitor wiring includes the workspace, Application Insights connection and profile sampling. Dev samples every trace and caps workspace ingestion.
- The AppHost uses module messaging descriptions to build Azure and emulator topics and subscriptions. Aspire 17's rule type omits SQL expressions, so the AppHost supplies the same `sys.Label` predicate through both configuration hooks. The emulator accepts a five-minute duplicate-detection window. Azure keeps ten minutes.
- The relay holds a non-pooled SQL session lock per module, reads by `OccurredAt` then `Id`, and uses the SDK's size-aware batch API. It marks only the rows it sends. Processors drive the inbox-backed dispatcher and settle each message from its outcome. The Worker uses its managed identity object ID as its audit actor in Azure.
- SDK container publishing uses `resolute-chiseled-extra` for the three hosts. Microsoft publishes the .NET 11 chiseled images on Ubuntu 26.04. [ASP.NET image tags](https://github.com/dotnet/dotnet-docker/blob/main/README.aspnet.md#full-tag-listing), [runtime image tags](https://github.com/dotnet/dotnet-docker/blob/main/README.runtime.md#full-tag-listing)

## Verification

- On Linux, `eng/verify-template.sh` passed all six cases on a disk-backed work directory. The default, no-workflows, no-CI and skip-restore cases passed 95 tests each. The no-sample and minimal cases passed 25 each. Each case built with zero warnings or errors and built all three file-based scripts.
- `eng/negative-checks.sh` produced the expected analyzer and architecture failures. The generated solution built after restoration.
- Aspire 17 published dev and prod. `az bicep build` compiled the main file (including both Entra templates in dev) and the separate API, Worker and migrations compute modules for each profile. Aspire-generated modules emitted linter warnings, including missing type metadata for the generated Azure Storage API version. The output showed the expected ingress, private endpoints and SQL filter. The migration identity was the sole app identity with an Aspire SQL ownership script. A separate publish and Bicep compile from a freshly generated `Acme.Shop` solution confirmed the `acme-shop` Entra prefix in both profiles.
- `aspire do build --environment dev` built all three images. Docker reported `11.0-resolute-chiseled-extra` as the base tag and UID `1654` for each.
- Local `aspire start` brought up the API, Worker and Service Bus emulator. Both health endpoints returned 200 and the anonymous Orders request returned 401. Posting an order produced one Worker confirmation with the original caller in the audit trail. Aspire Dashboard telemetry contained the producer and consumer spans, with the original caller in the consumer's `enduser.id` attribute. The loopback-only HTTP launch profile opts into Aspire's required HTTP setting. The detached launcher on this workstation needed `DOTNET_ROOT_X64` pointing at the installed .NET 11 runtime. [Aspire AppHost configuration](https://aspire.dev/app-host/configuration/)
- The chiseled API image served both probes with status 200 against local SQL. The chiseled MigrationService connected to the same database, confirmed both schemas were up to date, and exited successfully. With Aspire's Worker stopped, the chiseled Worker image relayed and consumed a new order event against SQL Server and the Service Bus emulator. The audit entry identified that Worker and the initiating caller.
- Verification used local Docker and generated artifacts. Azure resources were not created.

## Code review

**Standards.** The review caught broad SQL ownership, edits to previously applied migrations, oversized message batches, module-free startup, and a duplicate test that could pass when the broker dropped the copy. The revision uses a runtime SQL role and forward migrations, builds batches to the SDK's limits, initializes the empty registry, and verifies that the replay reached the subscription before checking settlement.

**Spec.** The review confirmed the need for the documented ingress parameter, retention settings and VNet outputs. The VNet ID and address space are outputs of the published `vnet/vnet.bicep` module. Follow-up review identified stale SQL principals when an Azure identity is replaced under the same name. The migration job reconciles the external principal by SID in a transaction and rejects a collision with a different principal type. The Entra application prefix comes from the generated project name.

## Deferred

| Work | Dependency |
| --- | --- |
| KEDA rules for Worker subscriptions | S10 |
| Entra-only Application Insights ingestion, telemetry details and alerts | S12 |
| Durable Task Scheduler and the workflow implementation | S13, phase 6 |
| PSRule over the publish artifacts and the deployment workflow | S14, phase 5 |
| Grafana dashboard | S15 |
| Audit retention and erasure, outbox cleanup, DLQ replay, and scheduled smoke job | Job work in phase 6 |
| Shared settings in App Configuration (design change approved 2026-12-03): `config/shared*.json`, the snapshot writer in the MigrationService, `SharedSettings__Snapshot` on every app, `SelectSnapshot` in ServiceDefaults, Data Owner for the migration identity, and the move of `AzureMonitor:SamplingRatio` from the hosts' files. The "flags only" code comments and the `__feature-flags-only__` select go then | Phase 4 |
| Runtime settings (approved 2026-12-03): `Select("Runtime:*")` with `RegisterAll` refresh (check it leaves the snapshot alone), `AddRuntimeOptions<T>` / `IRuntimeOptions<T>` with last-valid-value fallback, the rejection counter and alert #10, App Configuration audit logs to Log Analytics (verify the category), runbook list, architecture and unit tests. No sample runtime setting unless Orders needs one | Phase 4 |
