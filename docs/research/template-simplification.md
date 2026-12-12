# Simplification review of the .NET starter

12 December 2026 · Revision `b84fb86` · .NET SDK 11.0.101 · Aspire 17.0.1

**Start with what every new module copies.** The module template repeats test infrastructure and options registration. The next most useful change is to finish composing event handlers at startup so the Worker has less to decide on every delivery. All three changes fit the current project layout and keep the module author’s entry points.

> 🧠 **From Hindsight memory (Conventions and patterns)** — Modules declare publications and typed handlers. AppHost and Worker share those declarations and reject invalid combinations during composition. Job declarations also drive both hosts, and the Worker configures only the selected job.

I checked those constraints against the [module catalog](../../template/content/boring/src/Modules/Starter.Modules/ModuleCatalog.cs), [event composition tests](../../template/content/boring/tests/Starter.BuildingBlocks.Tests/IntegrationEventCompositionTests.cs), [job catalog](../../template/content/boring/src/BuildingBlocks/Starter.Platform/Jobs/PlatformJobs.cs) and [Worker](../../template/content/boring/src/Hosts/Starter.Worker/Jobs/WorkerJobs.cs). Keep the catalogs and their diagnostics.

## Changes worth making first

### 1. Share integration test setup across generated modules

**High payoff per module · reviewed in source.** Compare [OrdersApi](../../template/content/boring/tests/Modules/Orders/Starter.Orders.IntegrationTests/OrdersApi.cs#L12) with [ModuleNameApi](../../template/content/boring/templates/module/tests/Modules/ModuleName/Starter.ModuleName.IntegrationTests/ModuleNameApi.cs#L12). Both own the SQL fixture, API factory, metric listener, migration order, failure cleanup and final assertions. About 50 lines of lifecycle code will diverge in every project that adds modules.

Move that lifecycle into one disposable fixture in `Starter.Testing`. Keep the MSTest assembly hooks and module-specific queries in each assembly. Pass the test AppHost and module DbContext as type arguments so shared test code needs no reference to a concrete module. Keep the platform migration first, one SQL container per assembly, cleanup after partial startup and the metric violation check. Reuse the [existing SQL fixture](../../template/content/boring/tests/Starter.Testing/SqlServerFixture.cs#L27) and its single retry.

Verify with Orders, Billing with the example, and Inventory without it. Force a migration failure once to check disposal and the reported exception.

### 2. Let .NET register startup validators

**Low risk · prototyped.** Nine registrations under `src` and one in the module template bind options and register a validator separately. Use [AddOptionsWithValidateOnStart](https://learn.microsoft.com/en-us/dotnet/api/microsoft.extensions.dependencyinjection.optionsservicecollectionextensions.addoptionswithvalidateonstart?view=net-11.0) at the concrete call sites.

```csharp
builder.Services.AddOptionsWithValidateOnStart<OrdersOptions, OrdersOptionsValidator>()
    .BindConfiguration(OrdersOptions.SectionName);
```

Start with [Orders](../../template/content/boring/src/Modules/Orders/Starter.Orders/OrdersModule.cs#L112), the [module template](../../template/content/boring/templates/module/src/Modules/ModuleName/Starter.ModuleName/ModuleNameModule.cs#L76) and [built-in jobs](../../template/content/boring/src/BuildingBlocks/Starter.Platform/Jobs/PlatformJobsRegistration.cs#L19). Keep the [extra HTTPS check](../../template/content/boring/src/BuildingBlocks/Starter.Platform/ApiPlatform.cs#L42) and the [runtime binder callback](../../template/content/boring/src/BuildingBlocks/Starter.Modularity/Configuration/RuntimeOptions.cs#L36).

Two details matter. The overload adds a distinct validator alongside an existing one. Check intended overrides where [messaging](../../template/content/boring/src/BuildingBlocks/Starter.Messaging/MessagingRegistration.cs#L67) and [database options](../../template/content/boring/src/BuildingBlocks/Starter.Platform/Persistence/PlatformDatabase.cs#L27) currently use `TryAddSingleton`. Also update [negative check 9](../../eng/negative-checks.sh#L97), whose text replacement would silently stop exercising this rule. With only startup validation removed, the architecture test correctly failed for API, Worker and the expiry job.

### 3. Store JSON metadata with the validated handler

**Low risk · prototyped.** [IntegrationEventRegistry](../../template/content/boring/src/BuildingBlocks/Starter.Messaging/IntegrationEventRegistry.cs#L13) validates each consumer against the publisher and its JSON metadata. [Dispatch](../../template/content/boring/src/BuildingBlocks/Starter.Messaging/IntegrationEventDispatcher.cs#L63) then looks up the handler and the same metadata separately.

Use a local subject-to-publisher map containing both topic and `JsonTypeInfo` during composition. Put that metadata on `HandlerRegistration` in place of `EventType`. Dispatch can use `registration.Json` and `registration.Json.Type`. This removes one persistent dictionary, one lookup per message and a second missing-value branch. Keep the outbox lookup by CLR type, the module-and-subject inbox key, and the existing poison responses. Exercise malformed JSON and the Orders-to-Billing replay fixture before shipping.

### 4. Share script helpers with file-based app includes

**Low risk · prototyped.** [Bootstrap](../../template/content/boring/scripts/bootstrap.cs#L599) and [teardown](../../template/content/boring/scripts/teardown.cs#L227) each implement process execution, output formatting and tenant discovery. [Dev token](../../template/content/boring/scripts/dev-token.cs#L177) repeats bootstrap’s repository search.

Use [literal `#:include` paths](https://learn.microsoft.com/en-us/dotnet/core/sdk/file-based-apps#include) under `scripts/shared/`. Share the process runner that supports stdin, keep audience lookup in dev-token and keep Azure dependencies out of that script. The subdirectory matters because [verification](../../eng/verify-template.sh#L205) and [generated CI](../../template/content/boring/.github/workflows/ci.yml#L59) treat every top-level C# file as an executable. Check the generated tree snapshots and the no-CI case.

### 5. Remove two small AppHost indirections

**Low risk · verified against published output.** [Identity](../../template/content/boring/src/Hosts/Starter.AppHost/Infrastructure/Identity.cs#L9) returns two resources. Its caller only reads the primary registration. Return that builder directly and keep registering the conditional preauthorization template in place. Separately, extract one factory for the SQL environment variable built in [Compute](../../template/content/boring/src/Hosts/Starter.AppHost/Infrastructure/Compute.cs#L196) and [Jobs](../../template/content/boring/src/Hosts/Starter.AppHost/Infrastructure/Jobs.cs#L96). Keep the existing `AsProvisioningParameter` call and parameter name. Both Dev and Prod publish trees matched the originals.

**Rejected alternative.** In an isolated experiment, passing the database connection expression directly to `WithEnvironment` generated six additional SQL role scripts in each environment. They add the API, Worker, housekeeping, audit retention, audit erasure and order expiry identities to `db_owner`. The baseline generates only the migrations role script. This would undermine [runtime role management](../../template/content/boring/src/BuildingBlocks/Starter.Platform/Persistence/RuntimeRoleMembers.cs#L18). Add a publish check for unexpected SQL owner grants. Checking the Azure RBAC role list alone would miss this.

## Further opportunities and trade-offs

| Area | Smaller implementation | What to preserve or verify |
| --- | --- | --- |
| [Job registration](../../template/content/boring/src/BuildingBlocks/Starter.Modularity/Jobs/Jobs.cs#L44) | The [smoke job](../../template/content/boring/src/BuildingBlocks/Starter.Platform/Jobs/SmokeTest.cs#L76) is the only caller needing a factory. Register a named client with [AddAsKeyed](https://learn.microsoft.com/en-us/dotnet/core/extensions/httpclient-factory-keyed-di), inject it with `FromKeyedServices(nameof(SmokeTest))`, and register every job with `AddScoped<IJob, TJob>()`. | Prototyped successfully. Keep the client name and resilience settings. Removing the public factory parameter affects downstream custom jobs. Document the migration or retain it if projects rely on it. |
| [Teardown](../../template/content/boring/scripts/teardown.cs#L200) | Reuse the existing subscription client with [Azure.ResourceManager.KeyVault](https://learn.microsoft.com/en-us/dotnet/api/azure.resourcemanager.keyvault.deletedkeyvaultresource?view=azure-dotnet). Replace token acquisition, REST paths and JSON parsing with `GetDeletedKeyVaultAsync`, typed properties and `PurgeDeletedAsync(WaitUntil.Started)`. | Compiled with 1.4.0. This adds a direct package. Keep the lookup-only 404 handling, protection check, scheduled date and cancellation. Dry runs skip the destructive branch. Test these outcomes with a fake transport. |
| [SQL maintenance](../../template/content/boring/src/BuildingBlocks/Starter.Platform/Persistence/AuditMaintenance.cs#L9) | [Outbox cleanup](../../template/content/boring/src/BuildingBlocks/Starter.Messaging/OutboxCleanup.cs#L9) repeats schema discovery, identifier quoting and the batched delete loop. [Idempotency cleanup](../../template/content/boring/src/BuildingBlocks/Starter.Platform/Idempotency/IdempotencyCleanup.cs#L7) repeats the loop. Put job-only cleanup together in Platform and reuse `ModuleTables`. | Keep the predicates and retention periods explicit, especially the unsent outbox exclusion. Avoid a reverse dependency from Messaging to Platform. Check public callers before moving the type. Run [JobDatabaseTests](../../template/content/boring/tests/Modules/Orders/Starter.Orders.IntegrationTests/JobDatabaseTests.cs#L38) with batches smaller than the data set. |
| [Concurrency](../../template/content/boring/src/BuildingBlocks/Starter.Modularity/Concurrency.cs#L34) | [Cancel](../../template/content/boring/src/Modules/Orders/Starter.Orders/Features/CancelOrder/CancelOrderHandler.cs#L22) and [expedite](../../template/content/boring/src/Modules/Orders/Starter.Orders/Features/ExpediteOrder/ExpediteOrderHandler.cs#L25) decode the same header twice. Combine the comparison and original-value assignment in one operation that decodes once. | Keep 428 for missing headers, 412 before domain logic for stale values and the [EF concurrency check](https://learn.microsoft.com/en-us/ef/core/saving/concurrency) for races after loading. Preserve the [settled original-value rule](../design/design-api-pipeline.md#optimistic-concurrency-etag--if-match). |
| [Runtime options](../../template/content/boring/src/BuildingBlocks/Starter.Modularity/Configuration/RuntimeOptions.cs#L133) | [AddActivatedSingleton](https://learn.microsoft.com/en-us/dotnet/core/extensions/dependency-injection/auto-activation) can replace the six-method activator. | Tests passed with 11.1.0. It uses an ordinary hosted service, later than the current `StartingAsync`. Keep the existing activator if every hosted service must see an active subscription before startup. Retain last-valid-value handling and rejection metrics either way. |
| [Generated CI](../../template/content/boring/.github/workflows/ci.yml#L20) | Four jobs restore and build the solution. The first publishes no artifacts. Factor the repeated setup into a local composite action if keeping all job names and the initial build gate. | Sharing steps reduces YAML only. Removing the standalone build would also save one build but changes failure ordering and potentially required checks. Keep test isolation, coverage summaries and the contract baseline. |

Two small deletions can accompany related work. [SqlServerFixture](../../template/content/boring/tests/Starter.Testing/SqlServerFixture.cs#L28) and [AppFixture](../../template/content/boring/tests/Starter.SystemTests/AppFixture.cs#L22) both ignore the attempt number passed by [the retry helper](../../template/content/boring/tests/Starter.Testing/StartupDiagnostics.cs#L12). Use `Func<Task<T>>`. The [smoke system test](../../template/content/boring/tests/Starter.SystemTests/PlatformTests.cs#L25) can use [RunJobAsync](../../template/content/boring/tests/Starter.SystemTests/AppFixture.cs#L86) like its neighbors.

## Complexity that earns its place

- **Migration deployment.** Aspire supports [EF migration bundles](https://aspire.dev/integrations/databases/efcore/migrations/). Its [deployment guidance](https://aspire.dev/fundamentals/database-patterns/?orm=efcore#ensure-successful-migrations-deployment) still uses a custom step to run a manual Container Apps job and gate rollout. The [migration runner](../../template/content/boring/src/Hosts/Starter.MigrationService/MigrationRunner.cs#L26) also handles platform-first ordering and SQL membership. Keep the [deployment step](../../template/content/boring/src/Hosts/Starter.AppHost/Infrastructure/Migrations.cs#L28).
- **Worker configuration refresh.** [Microsoft’s background refresh guidance](https://learn.microsoft.com/en-us/azure/azure-app-configuration/enable-dynamic-configuration-dotnet-background-service) requires a refresh trigger. Removing the [timer](../../template/content/boring/src/BuildingBlocks/Starter.Platform/Features/FeatureFlagHosting.cs#L56) would leave an idle Worker without one.
- **Per-module relay.** A [fresh module](../../template/content/boring/templates/module/src/Modules/ModuleName/Starter.ModuleName/ModuleNameModule.cs#L27) has no publications yet still starts a sender, takes a SQL lock and polls. This is a real cost as module count grows. A simple `Publications.Count == 0` guard could strand pending rows after the last declaration is removed. Keep [one active relay per module](../design/design-messaging.md) unless a separate design decision covers draining and upgrades.
- **Per-module validation and tool restore.** Module-local `AddValidation()` triggers [cross-assembly source generation](../build/phase-2-orders.md). The [restore retry](../../template/content/boring/scripts/restore-tools.cs) targets a [specific SDK problem](https://github.com/dotnet/sdk/issues/53783). Retest on a cold cache with the pinned SDK before dropping it.

## Evidence and limits

I reviewed the generated solution, module template, scripts, test helpers, verification tooling and workflows. I used Firecrawl to check Microsoft, Aspire and upstream documentation. Experiments ran in a temporary export of the default template. No product or design changes were applied.

- The combined options, activation, handler registry and keyed client prototype passed 57 building-block tests and 73 architecture tests. A separate test resolved the smoke job, used a fake HTTP handler and checked its retry count and total timeout.
- The three scripts built and passed `--what-if` with shared source, including the typed Key Vault prototype. The destructive operations were never run.
- Local `aspire publish` comparisons covered Dev and Prod with the default sample. No Azure deployment, container integration or system tests, full switch matrix or CI run was performed.
