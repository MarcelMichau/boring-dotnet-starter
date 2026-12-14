---
description: Preview and replay a filtered Service Bus message after fixing the consumer.
---
# Replay dead-lettered messages

Replay one failed OrderPlaced event after fixing its consumer. Confirm the [failure and delivery policy](../reference/delivery.md) first. Replaying restarts delayed redelivery and can repeat external side effects.

## 1. Select a subscription

Check the Azure subscription and resource group. In Bash with `jq`, paste the `start_job` function from **Start a job with arguments** in your generated `docs/runbooks.md`. Use the [messaging topology](../reference/messaging.md) to confirm the topic, subscription and event subject.

```bash
az account show --query '[name,id]'
rg=rg-acme-shop-dev
selection=("DeadLetterReplay:Subscription=orders/orders"
           "DeadLetterReplay:Subject=orders.order-placed.v1"
           "DeadLetterReplay:Max=1")
```

## 2. Preview the match

```bash
start_job "$rg" dlq-replay job dlq-replay "${selection[@]}" "DeadLetterReplay:DryRun=true"
```

[Check the execution](run-a-job.md#3-check-the-execution) using `job=dlq-replay` and the returned execution name. Review its log. Stop if the match is unexpected. The limit caps the count and does not pin a specific message ID.

## 3. Replay and verify

Once approved, repeat the selection without the dry run.

```bash
start_job "$rg" dlq-replay job dlq-replay "${selection[@]}"
```

Check the new execution's per-subject count, the subscription's dead-letter count and the resulting order state. The copy targets only this subscription and retains the original message ID for inbox deduplication. An already processed message can therefore produce no new business change. If it dead-letters again, investigate before increasing the limit.
