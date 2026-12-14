# Durable workflows

Use a workflow when work must wait or resume across multiple steps. The optional Durable Task Scheduler stores orchestration progress. The Worker executes the orchestration and its activities.

The default solution includes the Orders example. The local scheduler emulator appears in Aspire. [Disable workflows](../reference/template-options.md#solution-options) if you only need messaging and background jobs.

```mermaid The consumer starts a workflow with a stable ID and the scheduler tracks progress between activities.
flowchart TD
    A[Message consumer] --> B[Start by instance ID]
    B --> C[Durable Task Scheduler]
    C --> D[Worker runs activity]
    D --> C
```

## Long workflows

- A consumer that starts a Durable Task orchestration uses a deterministic instance ID (e.g. `fulfil-order-{orderId}`) **and** dedupe statuses `Pending, Running, Completed, Failed`, and treats `OrchestrationAlreadyExistsException` as handled, so a redelivered message can't start it twice. Without dedupe statuses a completed instance is restarted ([ADR 0022](../adr/0022-run-workflows-on-durable-task-scheduler.md)). Re-running a failed instance is a deliberate act (new ID or purge), never a side effect of redelivery.
