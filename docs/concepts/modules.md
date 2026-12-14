# Modules and boundaries

Keep each business capability in one module. Hosts discover modules through the catalogue. Another module can depend on a public contract, but cannot access the implementation or its tables.

See the [project tree](../reference/solution-structure.md), [dependency rules](../reference/dependencies.md) and [module generation guide](../guides/add-a-module.md).

```mermaid Hosts use the catalogue, which references module implementations. Implementations depend on public contracts.
flowchart TD
    A[API and Worker] --> B[Module catalogue]
    B --> C[Orders]
    C --> D[Orders.Contracts]
    E[Another module] --> D
```

## Key decisions

- **Two projects per module**: `Starter.<Module>` (implementation, feature folders inside) + `Starter.<Module>.Contracts` (public surface).
- **Expected failures are values, modelled with C# 15 unions** — no exceptions for control flow, no Result library.
- **One Azure SQL database, one schema per module.**
- **One explicit list of modules**: each module's entry point implements `IModule`, and `ModuleCatalog.All` in `src/Modules/Starter.Modules` lists each module once. The API, the Worker, the MigrationService and the AppHost reference only the catalog and loop over it; no host references a module directly. Registration stays explicit (one line per module, no assembly scanning), in one file instead of five.

## Module anatomy (Orders)

```text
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

## Events

See [Messaging](reliable-messaging.md). In short: domain events stay inside a module and transaction; integration events go outbox → Service Bus topic per module → subscription per consumer → inbox.

## Hosts

- **Api**: one versioned route group `/v{version}`; each module maps its endpoints into it (`/v1/orders`). Registration is explicit — one line per module in `ModuleCatalog.All`, no assembly scanning. Writes outbox rows only; no Service Bus access. See [API pipeline](api-lifecycle.md).
- **Worker**: default mode is long-running (Service Bus processors, outbox relay, Durable Task worker, feature-flag refresh). Started as `job <name>` it runs one job and exits (scheduled jobs, `dlq-replay`, `smoke-test`, `audit-retention`, `audit-erase`).
- **External HTTP services**: `IModule.ExternalServices` declares each third-party HTTP dependency: its name, whether the API and the Worker call it, and whether it needs a Key Vault secret. A job lists the external services it calls in its `JobDescription`; that list is separate from its `JobAccess` (database, Service Bus, audit roles). Only the AppHost creates the Aspire resources and grants. The module owns the typed client and what an outage means. See the generated `docs/external-services.md`.

## AppHost

See [Environments](azure.md) for the full AppHost structure (`EnvironmentProfile`, `Infrastructure/*.cs`, Entra Bicep).

## Related decisions

- [ADR 0008: Compose modules and jobs from explicit declarations](../adr/0008-compose-modules-and-jobs-from-explicit-declarations.md)
- [ADR 0014: Run migrations as a job from a deploy pipeline step](../adr/0014-run-migrations-as-a-job-before-rollout.md)
- [ADR 0015: Model expected failures as C# unions](../adr/0015-model-expected-failures-as-unions.md)
