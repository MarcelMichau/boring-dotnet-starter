# Audit trail

Scope: a durable, queryable record of **who changed what, when, from what to what, and on whose behalf**, for every business change — separate from telemetry (which is sampled and expires after 30/90 days).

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

## What an audit entry looks like
Table per module schema, e.g. `orders.AuditEntries`:

| Column | Notes |
|---|---|
| `Id` | `Guid.CreateVersion7()` |
| `OccurredAt` | UTC, from `TimeProvider`; indexed for retention and paging |
| `Action` | Business verb, e.g. `orders.order.cancelled`; from the domain event raised in the same `SaveChanges`, else `orders.order.created` / `.modified` / `.deleted` |
| `EntityType`, `EntityId` | e.g. `Order`, the order ID; indexed together |
| `ActorId` | `oid` of the user or service that made the change (job name for scheduled jobs) |
| `ActorType` | `user` / `service` / `system` |
| `ClientAppId` | `azp` of the calling application |
| `OnBehalfOfId` | When the Worker makes a change caused by an earlier request, the original requester's `oid` |
| `Changes` | JSON: `[{ "property": "Status", "from": "Placed", "to": "Cancelled" }, …]`; classified properties appear as `{ "property": "DeliveryAddress", "changed": true }` with no values |
| `Reason` | Optional, when the use case captures one (e.g. cancel reason) |
| `TraceId` | Links to telemetry while telemetry still exists |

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
- **Across the outbox**: the outbox row stores the current actor's `oid` (`InitiatedBy` column); the relay sends it as the `initiated-by` application property (see [Messaging](messaging.md)). So "Thabo cancelled order 123 → Billing issued a refund" names Thabo in both modules' audit trails. The same value feeds `enduser.id` on the consumer's telemetry.

## Enforcing insert-only
- The migration for each module's audit table grants permissions to database roles (`AppRuntimeRole`); the MigrationService then makes each app identity a member of exactly one role, because a `DENY` in one role would override another role's grants:
  - The app role (API, Worker and jobs with database access): read and write on the module's schema, with `DENY UPDATE, DELETE` on `<module>.AuditEntries`.
  - The `audit-retention` role: `SELECT, DELETE` on audit tables only.
  - The `audit-erase` role: `SELECT` on `Id` and the actor columns, and `UPDATE` on the actor columns (`ActorId`, `OnBehalfOfId`) only.
- Database integration test: each app identity's role cannot `UPDATE` or `DELETE` audit rows.

## Retention
- **`audit-retention` scheduled Container Apps Job** (daily, from the Worker project): deletes entries older than the retention period, in small batches per module, logging counts per module.
- Retention period: `Audit:RetentionDays` per environment — prod 2557 days (7 years), dev 90 days — in the Worker's `appsettings.{Environment}.json` (a host setting; the retention job runs on the Worker image).

## Personal data & erasure
- Values of classified properties are never stored, so the only personal data in an audit entry is `ActorId` / `OnBehalfOfId` (Entra object IDs) and anything a module puts in `Reason`.
- Erasure requests: a documented runbook procedure using a dedicated, manually-run job (`audit-erase --actor <oid>`) that pseudonymises the actor columns for that `oid` (replaces it with a fixed tombstone value) — the history of *what* changed remains, *who* is removed.
- `Reason` fields are free text: modules must not put personal data in them (code review + documented convention).

## Reading the audit trail
- Each module exposes, e.g., `GET /v1/orders/{id}/audit`: cursor-paginated, newest first. A module from `boring-module` starts with a module-wide `GET /v1/<module>/audit?entityType=&entityId=`, since it has no entity yet.
- Paging, the cursor and the response (`AuditPage`; each entry carries `entityType` and `entityId`) are shared in `Starter.Modularity.Audit.AuditTrail`, so every module's endpoint behaves alike.
- Protected by a dedicated permission per module (`Orders.Audit.Read` scope / `Orders.Audit.Read.All` app role) — audit access is separate from data access; generated into the Entra app registration like every other permission.
- No cross-module audit query in the API; cross-module investigations go through the database or a later export.

## Rejected alternative
- **Azure SQL append-only ledger tables** (`WITH (LEDGER = ON (APPEND_ONLY = ON))`): engine-enforced and tamper-evident, but deleting older rows isn't supported and a ledger table can't be reverted to a normal table — so no retention purge and no erasure. Teams that need tamper evidence for a specific module can still choose it there.

## Tests
- Integration tests: each state-changing endpoint produces exactly the expected audit entry (action, changes, actor) in the same transaction; a rolled-back request produces none; classified properties never have values in `Changes`.
- Consumer tests: `OnBehalfOfId` carries the original requester across the outbox.
- Database tests: app identities can't update/delete audit rows; retention job deletes only expired rows; erase job only pseudonymises actor columns.
- Architecture tests: every aggregate root implements `IAuditable` or is marked `[NotAudited]` with justification (rule 17); every module exposes an audit read endpoint protected by an audit permission and a user role (rule 12).

## Related decisions

- [ADR 0006: Preserve audit history and request semantics](../adr/0006-preserve-audit-history-and-request-semantics.md)
