# Phase 7i — Ridgeline trial follow-ups

12 December 2026

The trial exercised two business modules, two jobs and three external HTTP providers. The template now
supports that pattern without adding a provider dependency to the Orders example. See the
[client and testing guide](../../template/content/boring/docs/external-services.md) and
[upgrade notes](../../CHANGELOG.md#phase-7i--ridgeline-trial-follow-ups).

## External dependencies

A module declares names and callers. Each job names only its own dependencies alongside its existing access flags.
AppHost validates origins and creates one [Aspire resource](https://aspire.dev/reference/api/csharp/aspire.hosting/externalservicebuilderextensions/)
per provider. A shared name must have consistent secret requirements. Only callers of protected services get a
vault reference and Secrets User. Development has a separate user-secrets ID shared by the consuming hosts.
The vault is still provisioned for each Azure environment. Assigning a role at vault scope permits reading all
its secrets. A real deployment must review any previously granted roles and arrange private-network access for
the operator who loads and rotates provider keys.

Two trial assumptions changed during verification.

- The send-count test showed that `ConfigureHttpClientDefaults` installs a shared `-standard` pipeline.
  Configuring a named client’s `<name>-standard` options silently left retries unchanged. The helper uses
  [Microsoft's replacement procedure](https://learn.microsoft.com/dotnet/core/resilience/http-resilience)
  and suppresses `EXTEXP0001` just for `RemoveAllResilienceHandlers` on 11.1.0. Smoke uses the same helper.
- [WithReference](https://aspire.dev/reference/api/csharp/aspire.hosting/resourcebuilderextensions/) describes
  `default__0`. Local dev and prod publishes on Aspire 17.0.1 emitted `services__rates__https__0` and `RATES`.
  The system fixture replaces the actual discovery entries and alias with ephemeral loopback HTTP endpoints.
  The test client uses scheme negotiation. Real origins are HTTPS-only.

## Checks and scope

- The `orders-modules` case adds an API lookup and module job, a second API-only reference, a handwritten
  replacement client, outage/recovery/replay tests and loopback request counts. It exercises real publisher
  metadata, SQL and broker redelivery. Infrastructure checks constrain the references and vault grants.
- The `modules` case uses EF 11 offline removal on an unshipped, unapplied migration in a disposable generated
  project. It checks the reverted snapshot, remaps the example to a replacement table and scaffolds a new
  migration before the fresh SQL tests. The published migration files in the repository are unchanged.
- The generated instructions cover first token creation, WSLc, interactive trust, Linux certificate lookup,
  route constraints, aggregate updates and bounded test concurrency. The disposable verifier repository uses
  an unsigned local fixture commit so it cannot request a developer signing key.
- For 10d, Cancel and Expedite share `OrdersDbContext.LoadForChangeAsync`. It returns a tracked order,
  a missing-order error or a stale-version error. Each handler still checks for a race at save time.
  The integration tests force a competing cancellation before the save and verify only the winner is
  persisted and audited. Filters and includes belong to the module, so the helper stays in Orders.
- The [10b SQL benchmark](../trials/ridgeline-sql-benchmark.md) compares two and ten integration assemblies,
  including overlapping runs and abrupt process exit. SQL remains isolated per assembly.
  No live paid provider, Key Vault rotation or Azure deployment is required by these tests.

After 10d the full source solution passed 272 tests on Windows with WSLc. All five TemplateVerifier variants passed.
The packed `orders-modules`, `modules` and `minimal` cases passed 286, 190 and 161 tests respectively.
After tightening secret-source selection, the updated Billing suite passed 18 tests, the cross-process
lookup, job and replay scenario passed again, and local dev and prod publish outputs had exactly the
API and refresh job vault grants. The nested POST probe failed rule 10 as intended.
