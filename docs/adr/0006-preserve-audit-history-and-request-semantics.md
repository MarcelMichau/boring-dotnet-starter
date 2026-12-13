# 0006. Preserve audit history and request semantics

- **Status:** Accepted
- **Date:** 2026-12-07
- **Related:** [Audit](../architecture/audit.md), [API pipeline](../architecture/api-pipeline.md)

## Context

The audit trail must record every business change in the same transaction, without storing sensitive values and without blocking retention and erasure. Requests that retry or race must behave predictably.

## Decision

**Audit.**
- Module `SaveChanges` dispatches domain events and writes audit entries in the business transaction.
- Handlers run in sequence, because they can share a `DbContext`.
- Audit metadata uses EF Core runtime annotations, avoiding reflection on each save and churn in migrations.
- Diffs use stored values. For classified values they record only that the value changed.
- Retention and erasure jobs work across conventional schema tables under separate roles. Erasure preserves the history of what changed.

**Concurrency.** Rowversion ETags keep concurrency checks across the read and the save.

**Idempotency.**
- The idempotency filter buffers the response for exact replay.
- It fingerprints the reserialized request body, so formatting can't change a request's identity.
- A lease lets a retry proceed after an abandoned attempt. The failure window is recorded in [API pipeline](../architecture/api-pipeline.md#idempotency-create-style-post).

**Runtime settings.** The sample records free delivery when the order is placed, so a new runtime threshold can't change past decisions.

## Consequences

- Audit rows are insert-only for app identities and survive erasure in pseudonymised form.
- A retried create with the same `Idempotency-Key` returns the original response. The same key with a different body is rejected.
