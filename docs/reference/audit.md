# Audit entries and retention

Each module owns an audit table. See [the audit model](../concepts/audit.md) for how applications write entries and preserve the initiating actor.

## What an audit entry looks like

Table per module schema, e.g. `orders.AuditEntries`:

| Column | Notes |
| --- | --- |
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
