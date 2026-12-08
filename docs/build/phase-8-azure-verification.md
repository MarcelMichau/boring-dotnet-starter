# Phase 8 · Azure verification (2026-12-08)

A fresh application generated from the template deployed through its GitHub Actions workflow to real Azure, worked end to end in dev and prod, and was torn down cleanly. Details per run: [Stage 1 runbook](phase-8-stage-1.md), [dev attempt 1](phase-8-dev-attempt-1.md), [dev run 2](phase-8-dev-run-2.md). Seven template defects surfaced; all are fixed (`7e22206`, `2fe3641`) and verified in Azure.

## Runs

| Run | Source | Generated app | Deploy runs | Resource lifetime | Outcome |
| --- | --- | --- | --- | --- | --- |
| Dev attempt 1 | `471e07f` | `cd4b53a` + `d59d7a4` | 48007039888, 48008329644 | 06:59:35–08:03:28Z (~64 min) | Stopped at image build; 3 defects |
| Dev run 2 | `7e22206` | `d7707ff`, `61487e6`, `42bfafd`, `b71b403` | 48019325662, 48024041765, 48025543228, 48028163870 | 08:22:57–10:12:53Z (~1 h 50 min) | Full Stage 2 matrix; 4 defects worked around |
| Dev run 3 | `2fe3641` | `7859a93` | 48051688257 (dev job) | 11:34:06–12:29:50Z (~56 min) | Fixes verified in Azure |
| Prod | `2fe3641` | `7859a93` | 48051688257 (prod job, re-run after approval) | 12:31:31–13:33:45Z (~62 min) | Prod shape and flow verified |

Scratch repository: `MarcelMichau/acme-shop-phase8` (immutable OIDC subjects; made public for the prod reviewer gate). Region `southafricanorth`. Each run had an independent Windows scheduled teardown armed at its deadline (dev T0 + 4 h, prod T0 + 2 h), removed only after verified cleanup.

## Defects found and fixed

| # | Defect | Fix | Verified |
| --- | --- | --- | --- |
| 1 | `bootstrap.cs` wrote the GitHub issuer with a trailing slash (SDK `Uri` serialisation); Entra rejected OIDC (AADSTS700211) | Direct ARM PUT with the exact issuer | Runs 2, 3, prod |
| 2 | `--check-roles` compared scopes case-sensitively (`resourcegroups` vs `resourceGroups`) | Case-insensitive comparison | Runs 2, 3, prod |
| 3 | Locked-mode restore failed in `aspire deploy` image builds (NU1004, no `linux-x64` in lock files) | `RuntimeIdentifiers` `linux-x64`; verify script builds host images | Runs 2, 3, prod |
| 4 | Dev teardown left the deterministic Key Vault name soft-deleted | `teardown.cs` purges vaults without purge protection, reports protected ones | Run 3 (purged), prod (reported until 2027-03-08) |
| 5 | Subscription filter declared as `$Default`; Azure rejects writes to it silently, leaving no rules, so every message was dropped | Named rule `subscription-filter` | Run 3 and prod: fresh subscriptions hold only that rule; orders ship |
| 6 | Runbook `job start --image/--args` dropped the job's environment; `dlq-replay`/`audit-erase` exited 139 | Runbook `start_job` keeps the job's container, replaces only args | Run 3: verbatim runbook helper, env 10/10 |
| 7 | Nobody received App Configuration Data Owner | Runbook documents the group grant and ~20 min propagation | Run 2 (manual grant) |

## Results

Dev (run 2, re-checked in run 3) passed: bootstrap, OIDC, role check, migration-before-rollout ordering, post-deploy and scheduled smoke, MigrationService without App Configuration access, Entra user scopes and service roles with 401/403, Orders idempotency (same id, 422 on a different body), If-Match concurrency (428/412/200/412), outbox → Service Bus → Worker → DTS through its private endpoint (one trace), feature flag and free-delivery threshold hot edits, invalid value keeping the last valid value with alert #10 firing, shared-settings roll and rollback on apps and all jobs, Billing module (schema, Entra permissions, topic, job), Worker scale 1 → 2 → 1, duplicate handling at broker and inbox, poison dead-lettering, targeted DLQ replay, audit erasure and retention, telemetry correlation and redaction, and all 15 dashboard queries returning data.

Prod passed: reviewer-gated deployment (approved by the operator through the GitHub API per explicit approval), OIDC with the prod subject, role check, migrations `migrations-qqgru9s` before API/Worker, 104/104 deploy steps first time, post-deploy and scheduled smoke; Service Bus Premium 1 MU zone-redundant, private, no local auth; SQL provisioned GP_Gen5_2 zone-redundant, private, Entra-only; Key Vault and App Configuration Standard with purge protection, private; DTS Consumption behind a private endpoint; internal zone-redundant ACA environment with two replicas per app; six approved private endpoints and seven linked private DNS zones; API name not publicly resolvable. From inside the environment (temporary job with a managed identity holding `Orders.Read.All`/`Orders.Write.All`): unauthenticated 401, POST 201, idempotent replay, order `Shipped` in ~10 s.

Unverified: Grafana dashboard visual rendering (queries verified; check in the next deployment). Action-group email/webhook delivery (no recipients configured). Load testing and regional failover were out of scope.

## Cleanup

All four groups deleted and verified independently: group absent, no resource with the run's suffix in the subscription, no Container Apps managed (`ME_`) group, Entra applications 404 in active and deleted items, deploy and test service principals gone, GitHub environment variables empty. The prod teardown rerun was a no-op (idempotent). Test-only Entra objects (Azure CLI service principal, admin grant, caller app) were created for token tests and deleted.

Expected soft-deleted residuals (not billed): prod Key Vault `kv-o5twxcukvhtdq` (purge protection, reserved until 2027-03-08) and prod App Configuration `config-o5twxcukvhtdq` (purge protection, until 2026-12-15). Dev vaults were purged. `config-ntdmsic5zsags` predates Phase 8. No active billable resources remain from Phase 8. The scratch repository is kept for the dashboard follow-up and should be deleted afterwards.

## Cost

Planning allowances were $25 dev and $15 prod. Actual lifetimes were about 4 h 50 min of dev across three runs and about 1 h of prod. Actual charges to be reconciled from Cost Management once billing data is available (typically 24–48 h).
