# Phase 8 · Dev run 2 (2026-12-08)

Second bounded dev run, from starter `7e22206` (the three fixes from [attempt 1](phase-8-dev-attempt-1.md)). The generated app deployed through GitHub Actions and was exercised end to end. Four further template defects were found (below); each was worked around in the run and is recorded as a deviation. Prod was not attempted.

## Targets and clock

| Item | Value |
| --- | --- |
| Package | `Boring.Templates.0.1.0-verify.1796717164` (sha256 `0d801412…5098`), matrix `default skip-restore orders-modules` with `VERIFY_INFRA=1` passed; template snapshots 5/5 |
| Generated commits | `d7707ff` baseline · `61487e6` sampling 0.5 · `42bfafd` revert · `b71b403` Billing (Stage 1 patches; Billing lock files regenerated) |
| Scratch repository | private `MarcelMichau/acme-shop-phase8`, immutable OIDC subject, `prod` blocked by an empty branch policy; each run's queued prod leg cancelled |
| Deploy runs | baseline 48019325662 (attempt 2 after KV purge) · settings 48024041765 · revert 48025543228 · Billing 48028163870 |
| Dev T0 | 08:22:57Z; testing finished and teardown started 09:32:40Z (deadline was 12:22:57Z) |
| Safety net | Windows scheduled task at T0+4h running an independent teardown script |

## Results

| Area | Result | Evidence |
| --- | --- | --- |
| Bootstrap with fixed issuer; OIDC; `--check-roles` | Pass, no manual steps | bootstrap log; run 48019325662 |
| `aspire deploy` first attempt | Fail: Key Vault name held by attempt 1's soft-deleted vault (finding 1); Entra SP creation hit Graph replication once and passed on the workflow retry | run 48019325662 attempt 1 |
| Migration ordering | Pass: `migrations-lwn2l2b` 08:44:14→08:44:57 succeeded, then API/Worker provisioned 08:44:57; also on each later deploy | deploy log |
| Post-deploy smoke | Pass on all four deploys; scheduled smoke observed (e.g. `smoke-test-29945355` 09:15) | job executions |
| MigrationService without App Configuration | Pass: its identity holds only Monitoring Metrics Publisher; no App Configuration env | role list |
| Health, 401 | Pass: live/ready 200; unauthenticated GET 401 | — |
| Entra user scopes | Pass: `Orders.Read` only → GET 404 (unknown id), POST 403; full scopes → 201 | Azure CLI delegated token |
| Entra service roles | Pass: app-only `Orders.Read.All` → GET 200, POST 403, audit 403 | test client |
| Orders create / idempotency | Pass: 201; same key + body → same id; same key + different body → 422 | — |
| Concurrency | Pass: no If-Match 428, stale 412, current 200, reused ETag 412 | flag on |
| Outbox → Service Bus → Worker → DTS | **Fail as generated** (finding 2); pass after workaround: `Shipped` in ~10 s; audit placed → confirmed → shipped; one trace spans API POST, Worker processing and DTS `StartInstance` | — |
| DTS private endpoint | Pass: Consumption scheduler; endpoint resolves to 10.10.2.7; all 5 private endpoints Approved | — |
| Feature flag | Pass: `Orders.ExpressCheckout` off → 404; on → endpoint active within ~30 s | — |
| Free-delivery threshold | Pass: absent (500) → false at 300; 200 → true within ~30 s; −1 → rejected, last valid value kept (true), API ready; rejection log + `acme.shop.runtime_settings.rejected` within 12 s; **alert #10 fired 09:30:28 (Sev3)**; restore → false; earlier orders keep their decision | App Configuration, telemetry, alerts |
| Shared settings roll / rollback | Pass: 0.5 then 1.0 on API, Worker and all 7 jobs, new revisions each time, migrations and smoke succeeded; original orders intact | `settings-0.5`, `settings-1.0` |
| Billing module | Pass: migration, Entra scopes and roles added without duplicates, `billing` topic, POST 201 / GET 200 / audit `billing.item.created`, `billing-schema-check` 09:30 "succeeded. Has items: True"; Orders flow unaffected | — |
| Worker scaling | Pass: 1 → 2 replicas at 09:09 under a 6,000-message synthetic backlog (`RunningAtMaxScale`, dev max 2); back to 1 at 09:23 after the 300 s cooldown | Replicas metric |
| Duplicates | Pass at both layers: broker duplicate detection (10 min) dropped an immediate copy; a copy resent after the window was processed with outcome `duplicate` | `messaging.handled` |
| Dead letters | Pass: invalid bodies dead-lettered as `poison`; dead-letter alert fired | — |
| Targeted DLQ replay | **Fail with the runbook command** (finding 3); pass via an execution that keeps the job's env: dry run, then replay of 3 messages to `orders/orders` only (re-poisoned as expected) | job executions |
| Audit erasure | Pass (same workaround): synthetic service actor replaced by `erased` in ActorId and OnBehalfOfId; preserved Orders audit untouched | API audit reads |
| Audit retention, housekeeping | Pass on manual start: retention deleted 0 entries > 90 days across both modules | job logs |
| Telemetry redaction | Pass: no customer fields, bearer tokens or JWT fragments in requests, dependencies, traces or exceptions | KQL |
| Dashboard | All 15 panel queries return data (App Insights and workspace); visual rendering **unverified** (operator unavailable during the window; check in the next deployment) | `dashboard-queries.txt` |
| Alerts observed | Dead letters, Job failed (the crashed DLQ start), Smoke test failed during first deploy (resolved), Runtime setting rejected | Alerts Management |

## Findings

1. **Dev teardown leaves the Key Vault soft-deleted, and its name is deterministic.** Redeploying the same environment within 90 days fails (`ConflictError: vault … exists in deleted state`). Fix: teardown purges the dev vault (dev has no purge protection), or the vault is created with `createMode: recover`.
2. **Service Bus subscriptions receive nothing in Azure.** The SQL filter is declared as rule `$Default`. ARM reports the PUT as succeeded, but no `$Default` rule exists afterwards (verified by repeated PUT/GET, also URL-encoded) and the auto-created TrueFilter is gone too, so the subscription has no rules and drops every message. Rules with any other name persist. S07 had left "validate rule application against Azure" open. Fix: declare the filter under a named rule. Workaround in this run: rule `subscription-filter` with the identical expression; it survived three later Bicep re-applies.
3. **The runbook's `az containerapp job start --image … --args …` drops the job's environment.** The execution template carries 0 of the job's 10 env vars; the Worker exits 139 immediately. Affects `dlq-replay` and `audit-erase`. Fix: document a start that keeps the job template (ARM `start` with the job's container plus new args, as used here), or let these jobs read their arguments from env so a plain `job start --env-vars` works.
4. **Nobody receives App Configuration Data Owner**, though the runbook says the team holds it in dev. The operator granted it manually; data-plane access took ~20 min to propagate. Fix: document the grant (or add an optional `dev_data_owners` parameter).

Also noted: Graph replication delayed the Entra SP once (handled by the workflow retry); the Azure CLI first-party service principal was absent in this tenant, so a delegated-token test needed one created (removed afterwards); API logs include Microsoft.IdentityModel informational traces in dev (PII hidden).

## Teardown

`teardown.cs` started 09:32:40Z and exited 0 at 10:12:53Z (Entra deleted and purged; apps, jobs, ACA environment and group deleted; GitHub `dev` variables removed). Group lifetime 08:22:57Z–10:12:53Z, about 1 h 50 min. The test caller app was deleted and purged and the Azure CLI service principal created for the test deleted (its grant with it).

Independent verification at 10:13:36Z: group absent; no resource with the run's suffix anywhere in the subscription; no `ME_` group for the environment; API, docs and caller applications 404 in active and deleted directory items; deploy identity, CLI and caller service principals 404; GitHub `dev` variables empty. The run's soft-deleted dev Key Vault (no purge protection) was purged so the next deploy can reuse the name; no deleted vaults remain. `config-ntdmsic5zsags` in the deleted App Configuration list predates Phase 8. The dead-man task was removed after verification. The scratch repository remains for the next run.
