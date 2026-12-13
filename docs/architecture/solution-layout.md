# Solution layout and module anatomy

`Starter` is the template's source name: `dotnet new boring -n Acme.Shop` renames every `Starter.*` to `Acme.Shop.*`.

## Key decisions
- **Two projects per module**: `Starter.<Module>` (implementation, feature folders inside) + `Starter.<Module>.Contracts` (public surface).
- **Expected failures are values, modelled with C# 15 unions** — no exceptions for control flow, no Result library.
- **One Azure SQL database, one schema per module.**
- **One explicit list of modules**: each module's entry point implements `IModule`, and `ModuleCatalog.All` in `src/Modules/Starter.Modules` lists each module once. The API, the Worker, the MigrationService and the AppHost reference only the catalog and loop over it; no host references a module directly. Registration stays explicit (one line per module, no assembly scanning), in one file instead of five.

## Solution layout

```
Starter.slnx
global.json                  # pins .NET 11 SDK; dotnet test in Microsoft.Testing.Platform mode
Directory.Build.props        # net11.0, C# 15, nullable, warnings-as-errors, analyzers (incl. BannedApiAnalyzers)
Directory.Packages.props     # Central Package Management (shared with scripts/)
NuGet.config                 # nuget.org only, package source mapping for every package
BannedSymbols.txt            # DateTime.Now/UtcNow, Task.Result, UseInMemoryDatabase, …
BannedSymbols.EnvironmentChecks.txt # IsDevelopment()/IsEnvironment() etc., banned outside Hosts
ps-rule.yaml                 # PSRule for Azure options
.ps-rule/                    # analyse.ps1 + justified, environment-scoped suppressions
.editorconfig                # incl. [scripts/**.cs]: LF, UTF-8 without BOM (shebang)
.gitattributes               # scripts/**/*.cs eol=lf
.github/workflows/           # ci.yml, deploy.yml + deploy-environment.yml (aspire deploy: dev, prod), codeql.yml
openapi/                     # committed, build-generated OpenAPI documents (v1.json)
contracts/                   # committed integration-event JSON Schemas
scripts/                     # .NET file-based apps: bootstrap.cs, teardown.cs, dev-token.cs, restore-tools.cs, test.cs
  shared/                    # C# helpers included by the script entry points with #:include
templates/module/            # the boring-module item template, names already substituted
docs/                        # runbooks.md, data-handling.md, external-services.md
src/
  Hosts/
    Starter.AppHost/         # Aspire: resources, wiring, Service Bus topology, Entra Bicep, Azure publish settings,
                             # shared settings (appsettings.json: SharedSettings), forwarded to every app and job
    Starter.ServiceDefaults/ # OpenTelemetry, health checks, resilience, service discovery, App Configuration,
                             # Key Vault references, shared-settings flattening
    Starter.Api/             # composition root only: auth, versioning, OpenAPI, Scalar, module registration
    Starter.Worker/          # composition root only: consumers, outbox relay, workflows, job runner
                             # (scheduled jobs, dlq-replay, smoke-test, audit-retention, audit-erase)
    Starter.MigrationService/# applies every module's EF migrations, then exits
  BuildingBlocks/
    Starter.SharedKernel/    # Entity, AggregateRoot, IDomainEvent, typed-ID helpers, shared error cases,
                             # ICurrentActor/IActorContext interfaces, IIntegrationEvent
    Starter.Messaging/       # outbox/inbox entities + EF config, relay, processors, dispatcher
    Starter.Modularity/      # what module code uses: IModule, permissions, error -> ProblemDetails mapping, idempotency +
                             # If-Match filters (IIdempotencyStore), ICurrentActor implementation, audit interceptor and
                             # audit-trail reading, module DbContext + migration helpers, runtime options, RequireFeature,
                             # IJob/JobDescription
    Starter.Platform/        # host composition, hosts only: AddApiPlatform (auth, versioning,
                             # OpenAPI + Scalar, rate limits, timeouts), feature-management + App Configuration refresh,
                             # caching, the idempotency store + platform schema, PlatformJobs, audit maintenance, role
                             # membership the MigrationService applies
  Modules/
    Starter.Modules/         # the module catalog: ModuleCatalog.All, the one explicit list; the only project referencing modules
    Orders/
      Starter.Orders/            # the module: internal by default
      Starter.Orders.Contracts/  # public surface: integration events, permissions, IOrdersModule query API
tests/
  Starter.Testing/                       # shared helpers: SQL fixture, token minting, API factory, auth-matrix
  Starter.TestAppHost/                   # SQL-only AppHost for the integration fixtures
  Starter.ArchitectureTests/             # ArchUnitNET + endpoint-metadata rules
  Starter.BuildingBlocks.Tests/          # unit: building blocks + service defaults
  Starter.ContractTests/                 # OpenAPI drift, event-schema compatibility
  Modules/Orders/
    Starter.Orders.Tests/                # unit: domain
    Starter.Orders.IntegrationTests/     # API in-process + real SQL engine
  Starter.SystemTests/                   # whole AppHost via Aspire.Hosting.Testing
```

See [Testing](testing.md) for what each test project covers.

## Dependency rules
The numbers are the architecture-test rule numbers in [Testing](testing.md#layer-4--architecture-tests-starterarchitecturetests-archunitnet), which also lists the endpoint, messaging and configuration rules.
- **Rule 1.** Nothing references a host. Hosts reference building blocks, `Starter.Platform`, `Starter.ServiceDefaults` and the module catalog, and reach modules only through the catalog.
- **Rule 2.** A module may reference another module's `.Contracts` only — never its implementation project.
- **Rule 3.** `.Contracts` projects reference only the BCL and `Starter.SharedKernel` (for `IIntegrationEvent`). They are the stable, versioned public API of a module, and consuming them never pulls in Service Bus, EF Core or ASP.NET Core.
- **Rule 4.** Building blocks and `Starter.Platform` never reference modules (and, by rule 20, not the module catalog either).
- **Rule 5.** A module's `Domain` namespace may not use EF Core, ASP.NET Core, or Azure SDK types.
- **Rule 6.** Module implementation types are `internal`; only the module entry point (`OrdersModule`) is public. Tests use `InternalsVisibleTo`.
- **Rule 7.** `Starter.Api` does not reference the Azure Service Bus SDK.
- **Rule 19.** Every module is listed once in `ModuleCatalog.All`, and no host references a module project directly (explicit registration safety net).
- **Rule 20.** Only hosts reference `Starter.Platform`, `Starter.ServiceDefaults` and the module catalog; modules use `Starter.Modularity`.

Reviewed, not tested:
- Each module's DbContext uses its own SQL schema. No cross-schema foreign keys or queries.
- Building blocks contain no business concepts (rule of thumb: if two modules disagree about it, it doesn't belong there).

## Module anatomy (Orders)

```
Starter.Orders/
  OrdersModule.cs            # public, implements IModule: name, messaging description, permissions, jobs, and the
                             # AddApi/MapApi/AddWorker/AddMigrations/AddWorkflows hooks and typed Jobs
  OrdersOptions.cs           # bound to "Orders", source-generated validator, ValidateOnStart
  OrdersRuntimeOptions.cs    # runtime setting Runtime:Orders:FreeDeliveryThreshold (IRuntimeOptions<T>)
  OrdersFeatures.cs          # feature-flag constants with [FeatureFlag(Owner, RemoveBy)]
  Domain/
    Order.cs                 # aggregate root; invariants live here; behaviour returns unions; RowVersion for ETags; IAuditable
    OrderLine.cs
    OrderId.cs               # strongly typed ID (readonly record struct)
    OrderStatus.cs
    Events/                  # domain events (in-process, same transaction): OrderPlaced, OrderCancelled, …
  Features/                  # vertical slices: one folder per use case
    CancelOrder/
      CancelOrderEndpoint.cs # route, permission, If-Match, maps request -> command, switches on result -> TypedResults
      CancelOrderRequest.cs  # DTO + built-in validation attributes
      CancelOrderHandler.cs  # returns CancelOrderResult union; no HTTP types
    ExpediteOrder/           # action endpoint behind a feature flag (RequireFeature)
    PlaceOrder/              # create endpoint: RequireIdempotencyKey
    GetOrder/                # returns ETag
    GetOrderAudit/           # audit read endpoint (Orders.Audit.Read + Orders.Auditor)
    OrderResponse.cs         # response DTO, VersionedOrder (response + ETag), JSON source-generation context
  IntegrationEvents/
    Publishing/OrderPlacedPublisher.cs   # domain event -> Contracts.OrderPlacedV1 -> outbox
    Consuming/OrderPlacedConsumer.cs     # handles OrderPlacedV1 on the module's own subscription (idempotent via inbox)
  Workflows/
    FulfilOrderOrchestration.cs          # Durable Task orchestration + activities
  Jobs/
    ExpireUnpaidOrdersJob.cs             # scheduled; runs as its own Container Apps Job
  Persistence/
    OrdersDbContext.cs       # schema "orders"; outbox, inbox and audit tables; LoadForChangeAsync
    Configurations/
    Migrations/              # incl. audit-table permission grants
Starter.Orders.Contracts/
  IntegrationEvents/OrderPlacedV1.cs
  OrdersPermissions.cs       # permission constants (incl. Orders.Audit.Read); also feed the Entra app registration Bicep
  OrdersRoles.cs             # user role constants (Orders.Auditor)
  OrdersTopic.cs             # the topic name subscribers use
  IOrdersModule.cs           # synchronous read API other modules may call in-process
```

## Expected failures: C# 15 unions

Conventions:
- **Shared error cases** live in `Starter.SharedKernel` as sealed records: `NotFoundError`, `ConflictError`, `RuleBrokenError`, `ForbiddenError`, `PreconditionFailedError`, `UnavailableError`. Module-specific error records are allowed inside the module.
- **Domain methods** that can fail return a small union of the success fact and the error(s), e.g. `union CancelOutcome(OrderCancelled, ConflictError)`.
- **Each handler declares its own result union** listing every outcome, e.g. `union CancelOrderResult(CancelledOrder, NotFoundError, ConflictError, PreconditionFailedError)`. The signature is the documentation.
- **Endpoints switch exhaustively** on the result — no `_` / `var` catch-all arms. With warnings-as-errors, adding a case breaks the build at every unhandled switch.
- **Error → HTTP mapping** is one `ToProblem()` extension per shared error type in `Starter.Modularity` (403, 404, 409, 412, 422, 503 ProblemDetails), so status codes are consistent across modules. `UnavailableError.ToProblem(response)` also takes the response, to set `Retry-After`.
- **Exceptions** remain for the truly unexpected (infrastructure failures, bugs); `IExceptionHandler` turns them into 500 ProblemDetails.
- Never return `default` for a union: a default union holds `null` and a switch on it throws `SwitchExpressionException`.

Example, from the Orders module (`Features/CancelOrder/`, `Persistence/OrdersDbContext.cs`). `LoadForChangeAsync` checks the ETag before any business rule runs, so a stale request gets 412 even if the order was cancelled meanwhile; `TrySaveChangesAsync` still catches a competing update after loading.
```csharp
internal union OrderForChange(Order, NotFoundError, PreconditionFailedError);   // OrdersDbContext.LoadForChangeAsync
internal union CancelOrderResult(VersionedOrder, NotFoundError, ConflictError, PreconditionFailedError);

internal sealed class CancelOrderHandler(OrdersDbContext db, TimeProvider clock)
{
    public async Task<CancelOrderResult> HandleAsync(CancelOrder command, CancellationToken cancellationToken) =>
        await db.LoadForChangeAsync(new OrderId(command.OrderId), command.IfMatch, cancellationToken) switch
        {
            Order order => await CancelAsync(order, command.Reason, cancellationToken),
            NotFoundError missing => missing,
            PreconditionFailedError stale => stale,
        };

    private async Task<CancelOrderResult> CancelAsync(Order order, string reason, CancellationToken cancellationToken)
    {
        if (order.Cancel(reason, clock.GetUtcNow()) is ConflictError conflict)
        {
            return conflict;
        }

        if (await db.TrySaveChangesAsync("order", order.Id.ToString(), cancellationToken) is { } stale)
        {
            return stale;
        }

        return VersionedOrder.From(order);
    }
}

// Endpoint
await handler.HandleAsync(new CancelOrder(id, request.Reason, ifMatch!), ct) switch
{
    VersionedOrder cancelled => TypedResults.Ok(cancelled.Order).WithETag(cancelled.ETag),
    NotFoundError e => e.ToProblem(),
    ConflictError e => e.ToProblem(),
    PreconditionFailedError e => e.ToProblem(),
}
```

Alternative considered: CSharpFunctionalExtensions `Result<T, Error>`. Rejected — adds a dependency to every Domain, the open `Error` base forces catch-all arms (no exhaustiveness), and handler signatures don't show which failures occur.

## Data
- One Azure SQL database, one schema per module. A module can move to its own database later because nothing crosses schemas.
- Outbox, inbox and audit tables live in each module's schema, so the business change, outgoing events and audit entries commit in one transaction.
- `platform` schema (owned by `Starter.Platform`) holds cross-cutting infrastructure tables: idempotency records.
- Migrations live in the module; `Starter.MigrationService` runs them all. Locally the API waits for it to finish (`WaitForCompletion`); in Azure it runs as a manual Container Apps Job, started by the AppHost's `run-migrations` pipeline step before the apps roll out (`Infrastructure/Migrations.cs`, [ADR 0014](../adr/0014-run-migrations-as-a-job-before-rollout.md)).

## Events
See [Messaging](messaging.md). In short: domain events stay inside a module and transaction; integration events go outbox → Service Bus topic per module → subscription per consumer → inbox.

## Hosts
- **Api**: one versioned route group `/v{version}`; each module maps its endpoints into it (`/v1/orders`). Registration is explicit — one line per module in `ModuleCatalog.All`, no assembly scanning. Writes outbox rows only; no Service Bus access. See [API pipeline](api-pipeline.md).
- **Worker**: default mode is long-running (Service Bus processors, outbox relay, Durable Task worker, feature-flag refresh). Started as `job <name>` it runs one job and exits (scheduled jobs, `dlq-replay`, `smoke-test`, `audit-retention`, `audit-erase`).
- **External HTTP services**: `IModule.ExternalServices` declares each third-party HTTP dependency: its name, whether the API and the Worker call it, and whether it needs a Key Vault secret. A job lists the external services it calls in its `JobDescription`; that list is separate from its `JobAccess` (database, Service Bus, audit roles). Only the AppHost creates the Aspire resources and grants. The module owns the typed client and what an outage means. See the generated `docs/external-services.md`.
- **Jobs**: the AppHost declares one Container Apps Job per job, all from the Worker project — `PublishAsScheduledAzureContainerAppJob` for cron jobs (cron in UTC), `PublishAsAzureContainerAppJob` (manual trigger) for `dlq-replay` and `audit-erase`. `smoke-test` is one scheduled job that the deploy workflow also starts on demand ([ADR 0025](../adr/0025-run-smoke-tests-as-one-scheduled-job.md)).
  - Each module declares its jobs in `IModule.Jobs`. `JobDescription.For<TJob>` binds a job's name, schedule and access to its implementation and the services it needs at startup.
  - The AppHost and the Worker compose the same list, platform jobs included, and reject duplicate names before provisioning or running a job. Started as `job <name>`, the Worker registers only that job's dependencies.
  - The migration job isn't one of these: it runs the MigrationService project and gates the deploy (see Data above).

## AppHost
See [Environments](environments.md) for the full AppHost structure (`EnvironmentProfile`, `Infrastructure/*.cs`, Entra Bicep).

## Related decisions

- [ADR 0008: Compose modules and jobs from explicit declarations](../adr/0008-compose-modules-and-jobs-from-explicit-declarations.md)
- [ADR 0014: Run migrations as a job from a deploy pipeline step](../adr/0014-run-migrations-as-a-job-before-rollout.md)
- [ADR 0015: Model expected failures as C# unions](../adr/0015-model-expected-failures-as-unions.md)
