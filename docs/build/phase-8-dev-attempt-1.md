# Phase 8 · Dev attempt 1 (2026-12-08)

The first bounded dev run stopped at image build. Nothing was exercised beyond bootstrap, OIDC, the role check and infrastructure provisioning. Dev was torn down and verified absent. The three template bugs it surfaced are fixed locally (below); a second bounded dev run is needed before any prod approval.

## Targets and clock

| Item | Value |
| --- | --- |
| Source | starter `471e07f`, package `Boring.Templates.0.1.0-verify.1796709171` (Stage 1) |
| Scratch repository | private `MarcelMichau/acme-shop-phase8`; immutable OIDC subject `repo:MarcelMichau@7761114/acme-shop-phase8@1488081557:environment:dev`; `prod` environment with a deployment branch policy that admits no branch |
| Region / group | `southafricanorth` / `rg-acme-shop-dev` |
| Dev T0 (first bootstrap write) | 06:59:35Z |
| Teardown start | 07:24:30Z (failure, not deadline) |
| Group deletion confirmed | 08:03:28Z (`teardown.cs` exit 0), independently 08:04:29Z |
| Billable lifetime | group ~64 min; provisioned resources ~07:05–08:03 |
| Safety net | Windows scheduled task at T0+4h running an independent teardown script, so cleanup didn't depend on the agent session; removed after verification |

## Results

| Check | Result | Evidence |
| --- | --- | --- |
| Bootstrap (providers, group, deploy identity, RBAC, Graph `Application.ReadWrite.OwnedBy`, GitHub variables incl. `Parameters__dev_allowed_ips`) | Pass | `bootstrap-dev.log` |
| OIDC login | **Fail as generated** (AADSTS700211); pass after correcting the issuer on the live credential | run 48007039888 attempt 1 |
| Deploy identity role check (`--check-roles`) | **Fail as generated**, twice; pass with a one-line fix (`d59d7a4` in the scratch repo) | run 48007039888 attempts 2–3, diagnostic job, run 48008329644 |
| `aspire deploy` infrastructure | Pass: 60 resources, all group deployments `Succeeded` (SQL serverless GP_S_Gen5_2 min 0.5, Service Bus, App Configuration, DTS, ACA env, 5 private endpoints, alerts, Grafana dashboard, Entra registrations and pre-authorization, migrations SQL roles) | `inventory-dev.json`, `deployments-dev.json` |
| `aspire deploy` image build | **Fail** (NU1004 on every image, including the one retry) | run 48008329644 |
| Migration ordering, smoke job, Entra auth, Orders, messaging, DTS, runtime settings, shared-settings roll/rollback, Billing, scaling, DLQ, audit jobs, telemetry, dashboard, scheduled smoke | **Not run** | — |
| Teardown | Pass: Entra apps deleted and purged; apps/jobs, ACA env, group deleted; GitHub `dev` variables removed | `teardown-dev.log` |
| Independent cleanup verification | Pass: group absent; no resources with the run's suffix in the subscription; no `ME_` managed group left for the environment; both Entra objects 404 in active and deleted items; deploy identity's service principal gone | — |

Residuals: soft-deleted Key Vault `kv-5ct322ltg756s` (no purge protection, scheduled purge 2027-03-08, not billed). The scratch repository stays for the next attempt and is deleted at the end of Phase 8.

## Findings and fixes

1. **Federated credential issuer had a trailing slash.** `FederatedIdentityCredentialData.IssuerUri` is a `Uri`; Azure.ResourceManager.ManagedServiceIdentities 1.4.1 (latest stable) serialises it as `https://token.actions.githubusercontent.com/`. Entra matches issuers exactly, so GitHub's token is rejected. Fix: `bootstrap.cs` writes the credential with a direct ARM PUT (`2023-01-31`) carrying the exact string.
2. **`--check-roles` never found the RBAC Administrator assignment.** `ResourceGroupResource.CreateResourceIdentifier` yields `/resourcegroups/`; ARM returns the scope as `/resourceGroups/`; `FindAsync` compared them with `==`. Bootstrap itself passed because it compared against the ID returned by `CreateOrUpdate`. Fix: case-insensitive comparison.
3. **Container images can't restore in locked mode.** `aspire deploy` publishes each image for `linux-x64` with `CI=true`, so locked restore sees a runtime identifier the lock files don't contain (NU1004). Stage 1 never built images: `aspire publish` emits Bicep only. Fix: `Directory.Build.props` declares `<RuntimeIdentifiers>linux-x64</RuntimeIdentifiers>`, so the generated lock files carry that RID; locked restore and lock files stay as decided (S18, decisions.md). `eng/verify-template.sh` now builds the Api, Worker and MigrationService images for `linux-x64` with `CI=true` under `VERIFY_INFRA=1`.

Fix 3 was proven on the generated app (locked `-r linux-x64` restore, locked solution restore and a Worker `PublishContainer` to an archive). Fixes 1 and 2 were proven against Azure only as hand-applied equivalents; the rewritten bootstrap call is verified live on the next run's first step.

## Next bounded dev run

Regenerate the app from the fixed template, rebuild the four commits (baseline, settings change, revert, Billing), re-bootstrap dev into the same scratch repository and repeat Stage 2 from the start with the same 4-hour deadline and an armed independent teardown.
