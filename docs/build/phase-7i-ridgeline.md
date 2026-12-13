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

## Retrofit follow-up · 13 December 2026

- **R1.** Both authorization suites build paths through `AuthorizationMatrix.PathFor`. A test-only
  [sample map](../../template/content/boring/tests/Starter.Testing/AuthorizationRouteSamples.cs) supplies
  values by endpoint name. Per-run overrides win for the parameters they supply. The `orders-modules`
  verification case exercises a named Billing endpoint with two length constraints and a bounded year.
  Removing its map entry made the policy test fail with the route, parameter and file to edit.
  Restoring the entry made it pass.
- **R2.** Sample-free output uses an explicitly labelled placeholder scope to initialize the local signing
  key. Endpoint examples use generic resources. Snapshot tests check both branches and the sample map link.
- **R3.** [The standard pipeline builder](https://learn.microsoft.com/dotnet/api/microsoft.extensions.http.resilience.httpstandardresiliencepipelinebuilderextensions.configure)
  passes options first and the service provider second. The client helper adapts that callback to
  `(services, options)` and retains the original overload. Tests count sends and reject invalid module
  settings at startup. Billing separates budget and credential validation so a missing key is reported once.
- **R4.** The [provider guide](../../template/content/boring/docs/external-services.md#first-paid-provider)
  documents the intentional last-provider priority of the dedicated credential store over environment
  variables and command-line settings. No host ordering or vault access changed.
- **R5.** The [upgrade recipe](../getting-started.md#upgrade-an-existing-project) preserves all three
  secret-store IDs. Applying the patch to a disposable old project reproduced the target files after
  normalizing those IDs. Packing an export without Git metadata raised the new warning. Passing the
  known commit through `SourceRevisionId` stamped both records. Keep tree hashes separate from commits.

All five snapshot cases passed. All eight generated cases built with warnings as errors, passed their
tests and completed the script checks on Windows with WSLc. The default, no-CI and skip-restore cases
each passed 275 tests, no-workflows passed 271, and minimal and no-sample passed 167 each.
After refreshing the local tool cache, the two module cases passed on rerun with 196 tests for
`modules` and 297 for `orders-modules`. The no-sample token command also passed a separate dry run.

## Worker shutdown in Orders system tests

The [no-ci redelivery test](https://github.com/MarcelMichau/boring-dotnet-starter/actions/runs/49088001946/job/150997867522)
and an earlier [orders-modules messaging test](https://github.com/MarcelMichau/boring-dotnet-starter/actions/runs/48794367155/job/150015499783)
both failed on Aspire's stop result before checking the Worker's state. The [no-ci rerun](https://github.com/MarcelMichau/boring-dotnet-starter/actions/runs/49088001946/job/151003017838)
passed all 275 tests on the same commit. Aspire 17.0.1 [reports this failure](https://github.com/microsoft/aspire/blob/81f56a6b6c58135826723e0e84426b2c42efcfe6/src/Aspire.Hosting/Dcp/DcpExecutor.cs#L1179-L1248)
when its [polling attempts](https://github.com/microsoft/aspire/blob/81f56a6b6c58135826723e0e84426b2c42efcfe6/src/Aspire.Hosting/Dcp/DcpPipelineBuilder.cs#L16-L35)
run out. The failed runs did not record whether the process subsequently exited.

Both test classes now use `AppFixture` to stop and restart the Worker. Even after an unsuccessful
stop command, the fixture waits up to 30 seconds for `Exited`, `Finished` or `NotStarted` before
letting a test take over the subscription. A timeout reports the last state and the command result.
Both classes now require a successful restart command and the `Running` state before continuing.

On Windows with WSLc, `dotnet eng/verify-template.cs -- no-ci orders-modules` passed 275 and
297 tests respectively, plus the script checks. All five snapshots passed. In a disposable
generated project, a simulated failed stop response exercised three paths. The fixture accepted
a later confirmed exit, propagated cancellation and failed after 30 seconds when the Worker
stayed running, reporting both the state and the original failure.

## Retrofit verification follow-up

- Billing reproduced two identical validation errors for `Rates:Retries=5`. Its standard HTTP
  handler always resolves the dedicated `RateBudget` during startup. Keeping the validator and
  removing the second startup registration gives one failure. Credentials retain independent
  startup validation. Both the generated client test and the Billing job test call `StartAsync`
  and require one `OptionsValidationException` containing exactly one failure.
- Packing checks the revision format and compares it to the top-level Git
  [SourceRoot](https://github.com/dotnet/sourcelink/blob/main/docs/README.md#sourceroot)
  revision supplied by the SDK. This rejects a tree hash and a different commit without invoking
  Git during packing. The default verification case tries a short revision and the actual Git tree ID.
  A source export lacks that independent comparison. A missing revision still produces a warning.
- Keep the endpoint-name map in the shared test project. Both authorization suites need the same
  constrained path, and the policy suite does not reference module integration tests. Group entries
  by module and leave scenario overrides in each matrix. This avoids adding test data to API metadata.
- The provider guide reserves `Runtime:` for Azure App Configuration because the hosts register it
  after external secrets. No provider order changed.

On Windows with WSLc, `dotnet eng/verify-template.cs -- orders-modules default` passed 298 and
275 tests respectively, the packaging checks and the script checks. All five snapshots passed.
Packing a separate export without Git metadata warned on an absent revision, rejected 40 non-hex
characters and stamped both records when supplied with the known commit.
