# Platform constraints

These constraints explain why the template uses specific versions, deployment settings and workarounds. Follow the linked records before changing a dependency.

## Platform facts the design relies on

Check the linked sources against your SDK and Aspire versions before adapting these defaults.

### .NET and Aspire

- .NET 11 went GA on 10 Nov 2026 (STS, 2 years); .NET 10 remains LTS, with support ending around the same time. Aspire 17 shipped in Nov 2026.
- C# 15 unions compile to structs; a default union holds null and throws `SwitchExpressionException` in a switch, so never return `default`.
- ASP.NET Core 11 emits OpenTelemetry semantic-convention HTTP server spans natively.
- Asp.Versioning.OpenApi 10.2.3 still requires OpenAPI.NET 2.x, which conflicts with ASP.NET Core 11. The template uses ASP.NET Core's document-name resolver instead ([ADR 0018](../adr/0018-generate-versioned-openapi-with-aspnet-core.md)).
- The parameterless `DistributedApplicationTestingBuilder.Create()` can't find AppHost metadata in a standalone test project; a SQL-only test AppHost works ([ADR 0017](../adr/0017-share-one-sql-container-per-test-assembly.md)).
- .NET file-based apps: `#:package` without versions works with central package management; implicit build files in parent folders apply to every file-based app beneath them; a shebang needs LF and no BOM; `#:include` and `#:ref` need .NET 11.
- `dotnet sln add` defaults to `--include-references true` in SDK 11 and fails when a referenced project is already in a solution folder ([dotnet/sdk#53825](https://github.com/dotnet/sdk/issues/53825)).

### Azure and Aspire hosting

- Aspire models VNets, subnets, NSGs, NAT gateways and private endpoints in the AppHost (`Aspire.Hosting.Azure.Network`, since 13.2). Shorthand NSG rules need explicit ports ([ADR 0011](../adr/0011-declare-the-network-in-the-apphost.md)).
- With a private endpoint on SQL, Aspire's default database roles need a deployment script inside the VNet, with its own storage account. The template clears them ([ADR 0033](../adr/0033-make-the-migrations-identity-the-sql-administrator.md)).
- Container Apps Jobs APIs in Aspire are stable since 13.4. `aspire deploy` doesn't run manual jobs or honour `WaitForCompletion` ([ADR 0014](../adr/0014-run-migrations-as-a-job-before-rollout.md)).
- Aspire's deployment state cache stores prompted values, possibly secrets, in plain text, so it isn't cached in CI.
- An `EndpointReference` passed to a Bicep template the same resource depends on deadlocks `aspire deploy`. `aspire publish` drops Bicep modules and non-string template parameters ([ADR 0013](../adr/0013-register-entra-applications-as-bicep.md)).
- Aspire's Durable Task Scheduler integration is emulator-only; Azure resources come from Bicep ([ADR 0022](../adr/0022-run-workflows-on-durable-task-scheduler.md)).
- A Container Apps environment's network type and subnet size can't be changed after creation. IP restriction rules must all be the same type (allow or deny), and internal environments accept private addresses only.
- Container Apps KEDA scale rules for Service Bus support managed identity (the `identity` property) ([ADR 0019](../adr/0019-scale-the-worker-with-keda-and-managed-identity.md)).
- A Service Bus private endpoint forces the Premium SKU, and Premium is zone-redundant by default in a region with zones.
- Abandoning a Service Bus message makes it available again at once, so a delay needs a scheduled message. The emulator supports scheduled messages, limits duplicate detection to five minutes, and refuses a topic with no subscriptions. Azure silently rejects writes to a subscription's `$Default` rule ([ADR 0016](../adr/0016-test-messaging-against-the-service-bus-emulator.md)).
- Opt-in ordering needs a single active outbox relay per module (a SQL app lock). Ordering by the writer's clock lets replicas' clock skew reorder one aggregate's events; an `IDENTITY` column doesn't fix it either, because EF inserts several rows in one `MERGE`. A `SEQUENCE` read when each row is added does.
- Private endpoints are billed per hour and per GB processed.
- App Configuration's Free tier has no Private Link; the Developer tier allows one private endpoint. Deploying key-values to a private-only store through ARM needs Azure Resource Management Private Link.
- App Configuration snapshots are immutable and can't be deleted, only archived. The template doesn't use them.
- The App Configuration emulator exists and Aspire can run it (`RunAsEmulator()`).
- Azure SQL append-only ledger tables block updates and deletes for everyone and can't have old rows deleted, which rules them out for audit retention and erasure.
- Azure Monitor dashboards with Grafana are free, live in the portal and deploy through ARM ([ADR 0024](../adr/0024-deploy-grafana-dashboards-as-bicep.md)).
- PSRule for Azure analyses ARM JSON compiled from Aspire's Bicep; its `.bicepparam` expansion loses most of `main.bicep` ([ADR 0023](../adr/0023-check-infrastructure-with-psrule.md)).

### Identity and libraries

- Microsoft.Identity.Web 4.18 defaults to the `AzureAd` configuration section and has no `EntraId` alias. Aspire 17's Entra ID integration (preview) injects `AzureAd__*`.
- Entra rejects a scope and an app role with the same value, and rejects pre-authorising a scope in the request that adds it. v2 tokens carry the client ID as `aud`.
- The Microsoft Graph Bicep extension is GA since July 2025, with v1.0 types at `br:mcr.microsoft.com/bicep/extensions/microsoftgraph/v1.0:1.0.0`. It supports no password credentials.
- Automating app role assignments to other identities needs a broad Graph permission, so it's kept out of the pipeline.
- Microsoft.FeatureManagement reads flags from any `IConfiguration` source with a 30 s default refresh. Its default ASP.NET Core targeting accessor uses `Identity.Name` and role claims; the template supplies an Entra `oid` and groups accessor. Evaluations emit `FeatureFlag` events on the `Microsoft.FeatureManagement` ActivitySource. `WithFeatureGate` gates minimal API endpoints. It has no flag lifecycle features.
- The Azure Monitor Distro uses rate-limited sampling by default (5 traces/s) and supports Entra auth through `Credential`. Its trace-based log sampler drops logs inside spans on .NET 11 ([ADR 0021](../adr/0021-entra-only-telemetry-ingestion-with-unsampled-logs.md)).
- EF Core's guidance recommends testing against the production database system rather than the in-memory provider.
