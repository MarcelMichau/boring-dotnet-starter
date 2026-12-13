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
BannedSymbols.txt            # DateTime.Now/UtcNow, Task.Result, UseInMemoryDatabase, IsDevelopment() outside Hosts, …
ps-rule.yaml                 # PSRule for Azure options + justified suppressions
.editorconfig                # incl. [scripts/**.cs]: LF, UTF-8 without BOM (shebang)
.gitattributes               # scripts/**/*.cs eol=lf
.github/workflows/           # ci.yml (PRs), deploy.yml (aspire deploy: dev, prod)
openapi/                     # committed, build-generated OpenAPI documents (v1.json)
contracts/                   # committed integration-event JSON Schemas
scripts/                     # .NET file-based apps: bootstrap.cs, teardown.cs, dev-token.cs
  shared/                    # C# helpers included by the script entry points with #:include
templates/module/            # the boring-module item template, names already substituted
docs/                        # design decisions, runbooks.md, data-handling.md
src/
  Hosts/
    Starter.AppHost/         # Aspire: resources, wiring, Service Bus topology, Entra Bicep, Azure publish settings,
                             # shared settings (appsettings.json: SharedSettings), forwarded to every app and job
    Starter.ServiceDefaults/ # OpenTelemetry, health checks, resilience, service discovery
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
  Starter.ArchitectureTests/             # ArchUnitNET + endpoint-metadata rules
  Starter.BuildingBlocks.Tests/          # unit: building blocks + service defaults
  Starter.ContractTests/                 # OpenAPI drift, event-schema compatibility
  Modules/Orders/
    Starter.Orders.Tests/                # unit: domain
    Starter.Orders.IntegrationTests/     # API in-process + real SQL engine
  Starter.SystemTests/                   # whole AppHost via Aspire.Hosting.Testing
```

See [Testing](testing.md) for what each test project covers.

## Dependency rules (each one is an architecture test)
1. Hosts may reference BuildingBlocks, `Starter.Platform` and the module catalog (modules only through it). Nothing references a Host.
2. A module may reference another module's `.Contracts` only — never its implementation project.
3. `.Contracts` projects reference only the BCL and `Starter.SharedKernel` (for `IIntegrationEvent`). They are the stable, versioned public API of a module, and consuming them never pulls in Service Bus, EF Core or ASP.NET Core.
4. BuildingBlocks and `Starter.Platform` never reference Modules or the module catalog.
5. A module's `Domain` namespace may not use EF Core, ASP.NET Core, or Azure SDK types.
6. Module implementation types are `internal`; only the module entry point (`OrdersModule`) is public. Tests use `InternalsVisibleTo`.
7. Each module's DbContext uses its own SQL schema. No cross-schema foreign keys or queries.
8. BuildingBlocks contain no business concepts (rule of thumb: if two modules disagree about it, it doesn't belong there).
9. `Starter.Api` does not reference the Azure Service Bus SDK.
10. Every module is listed once in `ModuleCatalog.All`, and hosts reach modules only through the catalog (explicit registration safety net).
11. Only hosts reference `Starter.Platform`; modules use `Starter.Modularity`.

## Module anatomy (Orders)

```
Starter.Orders/
  OrdersModule.cs            # public, implements IModule: name, messaging description, permissions, jobs, and the
                             # AddApi/MapApi/AddWorker/AddMigrations/AddWorkflows hooks and typed Jobs
  OrdersOptions.cs           # bound to "Orders", source-generated validator, ValidateOnStart
  OrdersFeatures.cs          # feature-flag constants with [FeatureFlag(Owner, RemoveBy)]
  Domain/
    Order.cs                 # aggregate root; invariants live here; behaviour returns unions; RowVersion for ETags; IAuditable
    OrderLine.cs
    OrderId.cs               # strongly typed ID (readonly record struct)
    OrderStatus.cs
    Events/OrderPlaced.cs    # domain event (in-process, same transaction)
  Features/                  # vertical slices: one folder per use case
    CancelOrder/
      CancelOrderEndpoint.cs # route, permission, If-Match, maps request -> command, switches on result -> TypedResults
      CancelOrderRequest.cs  # DTO + built-in validation attributes
      CancelOrderHandler.cs  # returns CancelOrderResult union; no HTTP types
    PlaceOrder/              # create endpoint: RequireIdempotencyKey
    GetOrder/                # returns ETag
    GetOrderAudit/           # audit read endpoint (Orders.Audit.Read)
  IntegrationEvents/
    Publishing/OrderPlacedPublisher.cs   # domain event -> Contracts.OrderPlacedV1 -> outbox
    Consuming/PaymentCapturedConsumer.cs # handles another module's integration event (idempotent via inbox)
  Workflows/
    FulfilOrderOrchestration.cs          # Durable Task orchestration + activities
  Jobs/
    ExpireUnpaidOrdersJob.cs             # scheduled; runs as its own Container Apps Job
  Persistence/
    OrdersDbContext.cs       # schema "orders"; includes outbox, inbox and audit tables
    Configurations/
    Migrations/              # incl. audit-table permission grants
Starter.Orders.Contracts/
  IntegrationEvents/OrderPlacedV1.cs
  OrdersPermissions.cs       # permission constants (incl. Orders.Audit.Read); also feed the Entra app registration Bicep
  IOrdersModule.cs           # synchronous read API other modules may call in-process
```

## Expected failures: C# 15 unions

Conventions:
- **Shared error cases** live in `Starter.SharedKernel` as sealed records: `NotFoundError`, `ConflictError`, `RuleBrokenError`, `ForbiddenError`, `PreconditionFailedError`, `UnavailableError`. Module-specific error records are allowed inside the module.
- **Domain methods** that can fail return a small union of the success fact and the error(s), e.g. `union CancelOutcome(OrderCancelled, ConflictError)`.
- **Each handler declares its own result union** listing every outcome, e.g. `union CancelOrderResult(CancelledOrder, NotFoundError, ConflictError, PreconditionFailedError)`. The signature is the documentation.
- **Endpoints switch exhaustively** on the result — no `_` / `var` catch-all arms. With warnings-as-errors, adding a case breaks the build at every unhandled switch.
- **Error → HTTP mapping** is one `ToProblem()` extension per shared error type in `Starter.Modularity` (403, 404, 409, 412, 422, 503 ProblemDetails), so status codes are consistent across modules.
- **Exceptions** remain for the truly unexpected (infrastructure failures, bugs); `IExceptionHandler` turns them into 500 ProblemDetails.
- Never return `default` for a union: a default union holds `null` and a switch on it throws `SwitchExpressionException`.

Example:
```csharp
internal union CancelOrderResult(CancelledOrder, NotFoundError, ConflictError, PreconditionFailedError);

internal sealed class CancelOrderHandler(OrdersDbContext db, TimeProvider clock)
{
    public async Task<CancelOrderResult> HandleAsync(CancelOrder cmd, CancellationToken ct)
    {
        var order = await db.Orders.FindAsync([cmd.OrderId], ct);
        if (order is null)
            return new NotFoundError("order", cmd.OrderId.ToString());

        db.UseExpectedVersion(order, cmd.IfMatch);   // sets the original rowversion from If-Match

        if (order.Cancel(cmd.Reason, clock.GetUtcNow()) is ConflictError conflict)
            return conflict;

        if (await db.TrySaveChangesAsync(ct) is PreconditionFailedError stale)
            return stale;

        return new CancelledOrder(order.Id, order.CancelledAt!.Value, order.ETag);
    }
}

// Endpoint
return await handler.HandleAsync(new(id, body.Reason, ifMatch), ct) switch
{
    CancelledOrder ok          => TypedResults.Ok(ok).WithETag(ok.ETag),
    NotFoundError e            => e.ToProblem(),
    ConflictError e            => e.ToProblem(),
    PreconditionFailedError e  => e.ToProblem(),
};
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
- **External HTTP services**. `IModule.ExternalServices` names each dependency and its API, Worker and secret requirements. `JobDescription.For` accepts names from its module independently of `JobAccess`. Only the AppHost creates Aspire resources. Module job hosts register the application cache. Typed clients and outage policy belong to the module.
- **Jobs**: the AppHost declares one Container Apps Job per job, all from the Worker project — `PublishAsScheduledAzureContainerAppJob` for cron jobs (cron in UTC), `PublishAsAzureContainerAppJob` (manual trigger) for `dlq-replay` and `audit-erase`. `smoke-test` is one scheduled job that the deploy workflow also starts on demand ([ADR 0025](../adr/0025-run-smoke-tests-as-one-scheduled-job.md)). Each module declares its jobs through `IModule.Jobs`, using `JobDescription.For<TJob>` to bind the name, schedule, and access to the implementation and its startup dependencies. AppHost and Worker compose the same catalog, including platform jobs, and reject duplicate names before provisioning or running a job. Worker registers only the selected job. The MigrationService deploy gate uses its own job.

## AppHost
See [Environments](environments.md) for the full AppHost structure (`EnvironmentProfile`, `Infrastructure/*.cs`, Entra Bicep).

## Related decisions

- [ADR 0008: Compose modules and jobs from explicit declarations](../adr/0008-compose-modules-and-jobs-from-explicit-declarations.md)
- [ADR 0014: Run migrations as a job from a deploy pipeline step](../adr/0014-run-migrations-as-a-job-before-rollout.md)
- [ADR 0015: Model expected failures as C# unions](../adr/0015-model-expected-failures-as-unions.md)
