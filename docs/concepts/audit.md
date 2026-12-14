# Business audit trail

The audit trail records who changed business data and on whose behalf. Unlike sampled traces, it commits with the change. See [audit entries and retention](../reference/audit.md) for the stored fields and access rules.

## Key decisions

- **Storage**: a normal SQL table per module, **insert-only for the apps** (not an Azure SQL ledger table). Supports retention and erasure; not tamper-evident against DBAs.
- **Retention**: prod 7 years, dev 90 days (settings per environment).
- **Scope**: changes only — reads/views are not audited. Read-auditing can be added per endpoint later if a specific record type needs it.

## Principles

- **Written in the same transaction as the change.** If the change commits, its audit entry commits; if it rolls back, so does the entry.
- **Automatic by default.** Aggregates are audited unless explicitly opted out.
- **Owned by the module.** Each module's audit table lives in its own schema, like its outbox and inbox.
- **Insert-only for the apps.** No application identity can update or delete an audit entry.
- **Personal data minimised.** Values of properties classified as personal data are never copied into the audit trail.

## How entries are written

- The EF Core `SaveChangesInterceptor` (which already dispatches domain events and writes outbox rows) also writes audit entries:
  1. For every tracked entity implementing `IAuditable` (all aggregate roots by default) that is Added / Modified / Deleted, compute property-level changes from the change tracker (including owned types and child entities of the aggregate).
  2. Take the `Action` from the aggregate's domain events in this unit of work (one entry per business action), falling back to a generic verb.
  3. Read the actor from `ICurrentActor` and add the `AuditEntry` to the same `DbContext` before commit.
- Opt-outs are explicit: `[NotAudited]` on a property (e.g. `RowVersion`, computed caches) or on an aggregate (rare; needs a justification comment).
- Classified properties (the same data classification attributes used for log redaction) are recorded as "changed", never with values.

## Actors

- `ICurrentActor` (read) and `IActorContext` (set, for non-HTTP units of work), scoped per unit of work. The interfaces live in `Starter.SharedKernel` so `Starter.Messaging` can set the actor without every `.Contracts` project pulling in ASP.NET Core; the implementation (token claims) lives in `Starter.Modularity`:
  - **API**: from the token — `oid`, user vs service, `azp`.
  - **Worker consumers**: `ActorId` = the Worker's own identity, `ActorType = service`, `OnBehalfOfId` = the message's `initiated-by` application property.
  - **Scheduled jobs**: `ActorType = system`, `ActorId` = the job name.
  - **Tests**: set explicitly.
- **Across the outbox**: the outbox row stores the current actor's `oid` (`InitiatedBy` column); the relay sends it as the `initiated-by` application property (see [Messaging](reliable-messaging.md)). So "Thabo cancelled order 123 → Billing issued a refund" names Thabo in both modules' audit trails. The same value feeds `enduser.id` on the consumer's telemetry.

## Enforcing insert-only

- The migration for each module's audit table grants permissions to database roles (`AppRuntimeRole`); the MigrationService then makes each app identity a member of exactly one role, because a `DENY` in one role would override another role's grants:
  - The app role (API, Worker and jobs with database access): read and write on the module's schema, with `DENY UPDATE, DELETE` on `<module>.AuditEntries`.
  - The `audit-retention` role: `SELECT, DELETE` on audit tables only.
  - The `audit-erase` role: `SELECT` on `Id` and the actor columns, and `UPDATE` on the actor columns (`ActorId`, `OnBehalfOfId`) only.
- Database integration test: each app identity's role cannot `UPDATE` or `DELETE` audit rows.

## Rejected alternative

- **Azure SQL append-only ledger tables** (`WITH (LEDGER = ON (APPEND_ONLY = ON))`): engine-enforced and tamper-evident, but deleting older rows isn't supported and a ledger table can't be reverted to a normal table — so no retention purge and no erasure. Teams that need tamper evidence for a specific module can still choose it there.

## Tests

- Integration tests: each state-changing endpoint produces exactly the expected audit entry (action, changes, actor) in the same transaction; a rolled-back request produces none; classified properties never have values in `Changes`.
- Consumer tests: `OnBehalfOfId` carries the original requester across the outbox.
- Database tests: app identities can't update/delete audit rows; retention job deletes only expired rows; erase job only pseudonymises actor columns.
- Architecture tests: every aggregate root implements `IAuditable` or is marked `[NotAudited]` with justification (rule 17); every module exposes an audit read endpoint protected by an audit permission and a user role (rule 12).

## Related decisions

- [ADR 0006: Preserve audit history and request semantics](../adr/0006-preserve-audit-history-and-request-semantics.md)
