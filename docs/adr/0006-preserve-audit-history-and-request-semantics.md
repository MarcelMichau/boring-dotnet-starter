# Preserve audit history and request semantics

Module SaveChanges dispatches domain events and writes audit entries in the business transaction. Handlers run in sequence because they can share a DbContext. Audit metadata uses EF Core runtime annotations to avoid per-save reflection and migration churn. Diffs use stored values and record only the fact that classified values changed. Retention and erasure jobs work across conventional schema tables under separate roles. Erasure preserves the history of what changed.

Rowversion ETags preserve concurrency checks across the read and save. The idempotency filter buffers the response for exact replay and fingerprints the reserialized request body so formatting cannot change its identity. The lease lets a retry proceed after an abandoned attempt, with the failure window recorded in the API design.

The sample records free delivery at order placement so a new runtime threshold cannot change past decisions.

See [audit design](../design/design-audit.md) and [API pipeline design](../design/design-api-pipeline.md).
