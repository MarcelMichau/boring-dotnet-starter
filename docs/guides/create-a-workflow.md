---
description: Register a new Durable Task orchestrator and verify a shipment without duplicating it.
---
# Create a durable workflow

Try a second fulfilment orchestrator in a disposable default solution with workflows enabled. Reuse the existing shipping activity and start logic. This lets you test a new workflow without changing the shipping rules or starting two workflows per order.

## 1. Define an orchestrator

Append this class to `src/Modules/Orders/Acme.Shop.Orders/Workflows/FulfilOrderOrchestration.cs`. The file already imports the Durable Task types.

```csharp
internal sealed class DispatchOrder : TaskOrchestrator<FulfilOrder, string>
{
    private static readonly TaskOptions s_retry = TaskOptions.FromRetryPolicy(
        new RetryPolicy(maxNumberOfAttempts: 5,
            firstRetryInterval: TimeSpan.FromSeconds(2), backoffCoefficient: 2));

    public override Task<string> RunAsync(TaskOrchestrationContext context, FulfilOrder input) =>
        context.CallActivityAsync<string>(nameof(ShipOrderActivity), input, s_retry);
}
```

The orchestrator schedules work and can replay. The activity owns database access, restores the initiating actor and handles an order that has already shipped. Keep non-deterministic calls out of the orchestrator.

## 2. Register and select it

In `OrdersModule.AddWorkflows`, use the following registration chain.

```csharp
workflows.AddOrchestrator<FulfilOrderOrchestration>()
    .AddOrchestrator<DispatchOrder>()
    .AddActivity<ShipOrderActivity>();
```

In `FulfilOrderOrchestration.StartAsync`, change only the first argument of `ScheduleNewOrchestrationInstanceAsync` to `nameof(DispatchOrder)`. Keep the instance ID, input, duplicate checks and cancellation token. Leave the original orchestrator registered for existing instances.

In `tests/Modules/Orders/Acme.Shop.Orders.IntegrationTests/OrderPlacedConsumerTests.cs`, change the expected name in the `started.Name.Name` assertion to `nameof(DispatchOrder)`. Keep `FulfilOrderOrchestration.InstanceIdFor(orderId)`. Run the [Orders integration tests](run-tests.md#2-exercise-real-dependencies) to check both values.

## 3. Verify execution

Run `dotnet test --project tests/Acme.Shop.SystemTests` with containers available. `OrderWorkflowTests` expects one shipment audit entry attributed to the customer.

For a visual check, [place a new order](../getting-started/first-order.md). Open the `workflows` dashboard in Aspire and find `fulfil-order-` followed by the new ID. Check the orchestration name, activity history and completion status. An old order ID may already be [protected against a duplicate start](../concepts/workflows.md).
