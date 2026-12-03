# Phase 4 — Scripts, tools manifest, shared and runtime settings

- **Date**: 2026-12-03
- **Done means**: the three scripts do their real work, with `--what-if` covered by `eng/verify-template.sh`. Shared and runtime settings from the phase 3 deferred table are implemented and tested, with `eng/negative-checks.sh` showing each new rule failing. The tools manifest pins `dotnet-ef` and the Aspire CLI.

## What landed

### Shared settings
- `config/shared.json` and `config/shared.{Dev,Prod}.json` hold the shared settings. `Starter.ServiceDefaults` links them into every host's output and container image.
- `AzureMonitor:SamplingRatio` moved from the hosts' `appsettings.Dev.json` files to `config/shared.Dev.json`.
- `SharedSettings` in ServiceDefaults does the flattening, the hash and the snapshot name. The AppHost and the MigrationService both call it.
- The AppHost references ServiceDefaults as a non-resource project. It sets `SharedSettings__Snapshot` on the API, the Worker and the migration job, and gives the migration job a reference to App Configuration with App Configuration Data Owner.
- `SharedSettingsSnapshot` in the MigrationService runs before the migrations:
  - it checks that its own files give the name the AppHost set;
  - it reuses a ready snapshot and recovers an archived one;
  - otherwise it stages the key-values under label `<hash>`, creates the snapshot (key composition), and deletes the staged keys;
  - it then archives all but the newest 10 `shared-*` snapshots.
- `AppConfiguration` in ServiceDefaults owns the App Configuration source. It selects the snapshot, adds `Select("Runtime:*")` with `RegisterAll` refresh, and adds `UseFeatureFlags`. The MigrationService calls `AddServiceDefaults(sharedSettingsFromFiles: true)` because it writes the snapshot. The `__feature-flags-only__` select and the "flags only" comments are gone.
- The refresh paths are renamed for what they now do: the API's `UseAppConfigurationRefresh` and the Worker's `AppConfigurationRefresher`. Both refresh runtime settings as well as flags.

### Runtime settings
- `AddRuntimeOptions<TOptions, TValidator>(section)` and `IRuntimeOptions<T>` live in `Starter.Modularity.Configuration`.
- The options bind without `BindConfiguration`, so `IOptionsMonitor` never re-validates inside a reload callback. `ValidateOnStart` still fails a revision whose startup value is invalid.
- A hosted service creates each `IRuntimeOptions<T>` at startup. It rebinds on reload and processes the section only when the section's own key-values changed.
- An invalid value is rejected:
  - the warning names the section and the errors, never the value;
  - `starter.runtime_settings.rejected` increments, tagged `options.type`, on meter `Starter.Configuration`, which ServiceDefaults exports.
- `docs/runbooks.md` in the template lists runtime settings (none yet) and has the "Runtime setting rejected" runbook.

### Tests
- **`tests/Starter.BuildingBlocks.Tests`** (new, unit, no Docker):
  - shared settings: flattening, name stability, collisions, an empty set;
  - runtime options: a valid refresh, an invalid refresh (kept value, warning, counter), the code default, invalid at startup, and a section outside `Runtime:`.
- **`ConfigurationRuleTests`** (architecture tests):
  - no key in both `config/shared*.json` and a host's appsettings;
  - `Runtime:` keys only in `appsettings.Development.json` and `appsettings.Testing.json`;
  - every `*RuntimeOptions` is registered through the helper and never injected as `IOptions`, `IOptionsMonitor` or `IOptionsSnapshot`;
  - per-host Dev and Prod startup tests: the API, the Worker and the MigrationService run `IAsyncStartupValidator` with fake wiring.
- **`eng/negative-checks.sh`**: checks 11–14 cover the new rules.

### Tools manifest
`.config/dotnet-tools.json` pins `dotnet-ef` 11.0.0 and `aspire.cli` 17.0.0, both past the two-week rule. The README runs `dotnet tool restore` first and uses `dotnet aspire`.

### Scripts
- **`dev-token.cs`** wraps `dotnet user-jwts`.
  - It reads the audience from `appsettings.Development.json`.
  - A user token carries `scp` (space-separated). A service token carries app roles, which user-jwts writes as `role`.
  - `oid` is derived from `--name`, so each caller keeps one audit identity.
  - It validates the permission format and the `.All` suffix on roles, and rejects mixing scopes and roles.
  - It points `--appsettings-file` at a temporary `.json` file, so `appsettings.Development.json` is never rewritten. This settles the phase 2 note.
- **`bootstrap.cs`**:
  - It resolves the tenant from ARM's unauthenticated challenge for the subscription.
  - It resolves the OIDC subject from GitHub's repository OIDC settings, or takes `--oidc-subject`.
  - It runs `aspire publish` through the pinned tool and collects the role definition IDs. It fails if any role assignment lacks a literal ID.
  - Then it creates or updates:
    - the resource group;
    - the deploy identity and its federated credential;
    - Contributor;
    - RBAC Administrator, with the condition, updated in place when the role list changes.
  - Role assignments use deterministic names and retry on `PrincipalNotFound`.
  - It grants Graph `Application.ReadWrite.OwnedBy`, or prints the admin command when the caller gets 403.
  - With `--ci github`, it creates the GitHub Environment (prod reviewers from `--prod-reviewers`) and sets the variables. With `--ci none`, it prints them.
  - It waits up to 5 minutes for the assignments to show.
- **`teardown.cs`**:
  1. Deletes the `<app>-api-<env>` and `<app>-docs-<env>` registrations by `uniqueName`, then purges them, polling the recycle bin for replication.
  2. Deletes the container apps and jobs.
  3. Deletes each Container Apps environment directly, retrying every 30 s until it is gone (up to 30 minutes).
  4. Deletes the resource group.
  5. Deletes the GitHub variables.
  - A step is skipped when its target is already gone.
- **Scripts in general**:
  - The GitHub repository is resolved only when it is needed, so `--what-if` works with `--oidc-subject` in a repository without a remote.
  - `eng/verify-template.sh` restores the tools and runs all three scripts' `--what-if` in every case.
- **Generated README**: prerequisites, tools, the local run, dev tokens, tests, where settings go, bootstrap, deploy and teardown. `template.json` enables `<!--#if -->` conditionals in Markdown.

## Findings (recorded in the design docs)

- **App Configuration snapshot writer.** Aspire has no client integration for `Azure.Data.AppConfiguration`, so the job creates `ConfigurationClient` with `DefaultAzureCredential`, the credential Aspire's provider integration uses.
- **`RegisterAll` and the snapshot** (verified in the provider's 8.6.1 source). `RegisterAll` checks only key-value selectors for changes; a snapshot selector has no ETags. A detected runtime-setting change reloads every selection, the snapshot included, and gets the same values back.
- **Fresh clones.** A fresh clone needs no `aspire setup`: building the AppHost extracts the CLI bundle into `~/.aspire`, even with no Aspire CLI on the `PATH`.
- **GitHub OIDC subject.** GitHub's repository OIDC settings now report `use_immutable_subject` and `sub_claim_prefix`, so the bootstrap needs no creation-date guess.
- **`dotnet user-jwts` limits.** Duplicate `--claim` keys fail (`Argument_AddingDuplicateWithKey`), so app roles go through `--role`. Microsoft.Identity.Web authorizes `role` as it does `roles`: checked against the local API, it returned 403 for a token without the role and passed tokens with it.
- **Audit log category.** The App Configuration audit log category is `Audit` (table `AACAudit`).
- **Startup validation.** .NET 11 marks `IStartupValidator` obsolete (SYSLIB0066); the startup tests use `IAsyncStartupValidator`.

## Choices made inside the design (no design change)

- With no shared settings, an environment has no snapshot: the AppHost sets no `SharedSettings__Snapshot`, the job writes nothing, and the apps select none. Prod is in that state today, because `config/shared.Prod.json` is empty.
- Each runtime-setting edit is applied or rejected once, not on every reload. One reload raises a change notification per provider.
- A new unit test project, `Starter.BuildingBlocks.Tests`, holds unit tests for platform code. `design-testing.md` and `design-solution-layout.md` show it.
- Bootstrap also sets `AZURE_SUBSCRIPTION_ID` (for `azure/login`) and `Azure__TenantId`.

## Verification

- `dotnet test` on the template content: 117 passed. That is the 95 from phase 3, 13 building-block tests, and 9 configuration rule and startup tests.
- `eng/negative-checks.sh`: all 14 checks produced the expected failures and restored the tree.
- `aspire publish` succeeded for dev and prod.
  - **Dev**: the API, the Worker and the migration job carry `SharedSettings__Snapshot=shared-d2562dc31ecea0b9`. The job has `ConnectionStrings__config` and App Configuration Data Owner. The apps keep Data Reader.
  - **Prod**: no snapshot variable, because there are no shared settings.
- `dotnet publish` of the API puts `config/shared*.json` in the output.
- **Scripts**:
  - `bootstrap.cs --what-if` resolved this subscription's tenant, the repository's immutable OIDC subject, and the seven roles the dev AppHost grants.
  - `teardown.cs --what-if` and `dev-token.cs` (user and service tokens, decoded) worked.
- `eng/verify-template.sh` passed all six cases. The default, no-workflows, no-CI and skip-restore cases passed 117 tests each; no-sample and minimal passed 47 each. Each built with zero warnings. Each built all three scripts and ran their `--what-if`; bootstrap's what-if ran `aspire publish` in the generated repository. The README's Markdown conditionals rendered for `--ci none`. The README's resource-group example then showed the template's lowercase substitution (`rg-acme.shop-<env>`), so it now describes the name instead.

## Azure run (2026-12-03, approved)

- **First bootstrap** (`bootstrap.cs --environment dev`, `southafricanorth`), checked independently afterwards with `az`, Graph and `gh`:
  - it created `rg-starter-dev` and `id-starter-dev-deploy`, with the immutable-subject federated credential;
  - it assigned Contributor and the conditioned RBAC Administrator;
  - it granted Graph `Application.ReadWrite.OwnedBy` (the caller is an admin);
  - it set the seven variables on a new `dev` GitHub Environment;
  - the propagation wait finished without timing out.
- **Rerun**: every step reported "already" and no assignment was added.
- **GitHub variable names**: GitHub stores them in upper case (`AZURE__LOCATION`). .NET configuration keys are case-insensitive, so this is harmless. Phase 5's workflow should read them as `vars.Azure__Location`, which GitHub matches case-insensitively.
- **Teardown**:
  - it found no app registrations (nothing had been deployed) and deleted the resource group, which took about 5 minutes;
  - deleting the identity removed its service principal and with it the Graph grant;
  - it deleted the GitHub variables (`gh variable delete` matched them case-insensitively);
  - a second teardown found nothing left to do.
  - The empty `dev` GitHub Environment remains, as designed: teardown removes only the variables.
- **Not covered**:
  - The app-registration purge and the Container Apps environment path need a deployed environment.
  - So do the snapshot over the private endpoint, new revisions on a settings-only change, and an older revision reading its own snapshot.
  - These move to the phase 8 end-to-end run.

## Deferred

| Work | Dependency |
| --- | --- |
| App Configuration `Audit` diagnostic setting to Log Analytics. Azure.Provisioning.Monitor is still beta (1.0.0-beta.2), so it lands with the other monitoring resources | S12, phase 6 |
| Alert #10 (runtime setting rejected) as code | S12, phase 6, with the other alerts |
| The deploy workflow's role-coverage check, which reuses bootstrap's `aspire publish` parsing | Phase 5 |
| A deployed environment: the snapshot over the private endpoint, new revisions on a settings-only change, an older revision reading its own snapshot, teardown's app-registration purge and environment deletion | Phase 8 end-to-end run |
| Whether App Configuration accepts an empty snapshot is unknown; it's avoided by not creating one | — |
