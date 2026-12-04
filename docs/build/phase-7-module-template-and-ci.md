# Phase 7 — `boring-module` and template CI

- **Date**: 2026-12-03
- **Done means**:
  - every generated repository carries `boring-module`, which adds a module that builds and passes its tests once its printed lines are in;
  - the architecture tests name any missing registration line, the AppHost's included;
  - snapshot tests cover the `boring` template's output for each switch combination;
  - `eng/verify-template.sh` adds modules, then runs PSRule and actionlint over each combination;
  - a template CI workflow runs all of it.

No spike was needed: S17 settled the mechanisms (post actions, the nested template, TemplateVerifier). Four design changes were approved on 2026-12-03 and applied to `design-template.md`, `design-audit.md`, `design-messaging.md` and `decisions.md`:

- AppHost references instead of ArchitectureTests;
- the fuller printed lines and per-host checks;
- shared audit reading with a module-wide endpoint;
- the emulator's placeholder subscription.

## What landed

### `boring-module` (`templates/module/` in each generated repository)
- **Template configuration.**
  - It's committed as `_template.config/template.json.in` and `dotnetcli.host.json.in`. The outer template renames them to `.template.config/` and substitutes the solution name, as S17 found.
  - The inner `sourceName` is `ModuleName`; its lower-case form names the schema, topic and route (`billing`).
  - Its own conditionals (`#if (withExample)`) are wrapped in `//-:cnd:noEmit`. The `workflows` conditionals are left for the outer template.
- **Post actions:**
  1. a run-script `dotnet sln <name>.slnx add --include-references false` adds the four projects;
  2. the add-reference post action references the module from Api, Worker, MigrationService and AppHost;
  3. a restore;
  4. the manual instructions print every registration line with the real names, plus the snapshot update for the OpenAPI document.
- **The module.** Each new module comes with:
  - `<Module>Module`, with `Messaging` (its topic, no subscriptions), `Jobs` (empty), and `Add<Module>`, `Map<Module>`, `Add<Module>Worker`, `Add<Module>Job` and `Add<Module>Migrations` (plus `Add<Module>Workflows` with `--workflows`);
  - permissions, including `<Module>.Audit.Read`;
  - an options class with its validator;
  - a DbContext with outbox, inbox and audit tables;
  - one initial migration that also grants `app_runtime` access and makes the audit table insert-only;
  - `GET /v1/<module>/audit`.
- **Tests.** The unit tests cover the permission names. The integration tests run the authorization matrix and the audit endpoint's 200, 403 and 400 responses against SQL Server.
- **`--with-example`** adds one feature end to end:
  - the aggregate `<Module>Item` and its domain event (the audit verb);
  - `POST /v1/<module>/items`, with an idempotency key and a 409 on a taken name;
  - `GET /v1/<module>/items/{id}`, with an ETag;
  - a second migration, and unit and integration tests.

### Shared audit-trail reading
`Starter.Modularity.Audit.AuditTrail` moves out of Orders and is now shared by every module's audit endpoint:

- reading the paging parameters, with a 400 for a bad `limit` or `cursor`;
- one page, newest first, with the `(OccurredAt, Id)` cursor;
- the response types and their JSON metadata, registered by `AddApiPlatform`.

Orders' handler now only filters and returns its 404. `AuditEntryResponse` gains `entityType` and `entityId`, so a module-wide trail says what each entry is about. `openapi/v1.json` changes accordingly.

### Registration safety net
- **Hosts.** `Hosts_ReferencedModules_AreRegistered` now checks each host's own methods, not just "some `Add*`". For example, the Worker's jobs loop calls `Add<Module>Job`, which used to hide a missing `Add<Module>Worker()`. The methods are:
  - Api: `Add<M>` and `Map<M>`;
  - Worker: `Add<M>Worker`, plus `Add<M>Job` and `Add<M>Workflows` when the module declares them;
  - MigrationService: `Add<M>Migrations`.

  The message names the line to add.
- **AppHost.** `AppHost_ReferencedModules_AreListedInModulesCs` is new. The AppHost isn't loaded by the architecture tests, so it reads the AppHost's project file and `Modules.cs`, and requires `<M>Module.Messaging`, `<M>Module.Jobs` and `<M>Permissions.All` for each referenced module.
- **AppHost project file.** It marks every module reference `IsAspireProjectResource="false"` with one `Update` item, so a reference the post action adds needs no extra metadata.

### Entra Bicep with no modules
For a repository with no modules yet (`--sample-module false`) and `--ci github`, PSRule's template expansion failed on `entra.bicep`. The permissions are then `'[]'`, and the expansion turns `json('[]')` into an array holding one empty array. Its CI `infra` job would have failed from the first push.

`entra.bicep` and `entra-preauth.bicep` now drop empty elements (`filter(..., p => !empty(p))`, a no-op in Azure) and build the scopes and roles with `map()`. Found by PSRule over each combination. Phase 5 ran PSRule on the default case only.

### Local Service Bus emulator
The emulator refuses a topic without subscriptions ("At least one subscription required per topic"), and a new module's topic has none. In the emulator configuration only, such a topic gets a `no-subscribers` subscription whose filter is `1=0`. Azure is unchanged. Found by the `modules` verification case: the system tests' AppHost never started.

### Template tests and CI
- **`template/tests/Boring.Templates.Tests`.** TemplateVerifier runs the `boring` template for five switch combinations (default, no-sample, no-workflows, no-ci, minimal) against `Snapshots/<case>/`.
  - Each snapshot holds the file tree (`tree.txt`), the contents of the files the switches shape, and `dotnet new`'s output. Those files are the solution, the hosts' `Program.cs` and project files, `Modules.cs`, `WorkerJobs.cs`, and both templates' configuration.
  - GUIDs are scrubbed, because `UserSecretsId` is new on every run.
  - The custom directory verifier, Verify pinned at 28.12.0, and Dependabot's `Verify* >= 33` ignore follow S17. The ignore is in the repository's new `.github/dependabot.yml`.
- **`eng/verify-template.sh`:**
  - takes case names;
  - commits each generated repository first, as after a clone;
  - has two module cases:
    - `modules` (no sample module): Billing with the example, plus Inventory;
    - `orders-modules` (`--workflows false`): Billing next to Orders.

    Each module case checks that the printed instructions contain every line. It then applies them with `eng/register-module.py`, accepts the OpenAPI snapshot, builds and runs everything. Finally it removes `builder.AddBillingWorker();` and then `BillingModule.Messaging,`, checking each time that the architecture tests fail and name the line.
  - `VERIFY_INFRA=1` adds `aspire publish` for dev and prod, PSRule for each (with `--ci github`), and actionlint (a local binary or the `rhysd/actionlint:1.7.12` image).
- **`.github/workflows/template-ci.yml`:**
  - `snapshots`: the TemplateVerifier tests;
  - `verify`: one job per case, with `VERIFY_INFRA=1` and PSRule 2.9.0 / PSRule.Rules.Azure 1.47.0, as in the generated CI.

### Documentation
- Generated `README.md`: "Add a module".
- `src/Modules/README.md`.
- `docs/getting-started.md`: the switches table is current and `boring-module` is mentioned.
- `docs/developing.md`: the module template, the snapshot tests, the verification cases and template CI.

## Choices inside the design
- **The audit endpoint of a new module is module-wide** (`GET /v1/<module>/audit?entityType=&entityId=`), because a module starts with no entity. Orders keeps its per-order route.
- **The example is an item with create and get.** It shows the union result, the idempotency key, the ETag, the domain event as the audit verb, and the migration. It publishes no integration event: Orders already shows the outbox, and an event would add a contract snapshot to every example.
- **The empty options class has a hand-written validator.** The options validator generator refuses a class with no properties (SYSLIB1203). The comment says to switch to `[OptionsValidator]` once there's a property.
- **Snapshots keep contents only for the switch-shaped files.** Every file of five combinations would be roughly 1,100 files to review on any change. The tree catches added and missing files; `eng/verify-template.sh` checks that the output builds and passes its tests.
- **The module template's restore post action** restores its primary outputs (the template engine's behaviour). The hosts' lock files update on the next build; commit them with the module.
- **`eng/negative-checks.sh` stays manual.** It reports rather than failing, and the module cases' missing-line checks cover the new rule.

## Findings
- **The Service Bus emulator needs a subscription on every topic** (see above).
- **PSRule expands `json('[]')` wrongly** (see above).
- **Lock files after adding a module.** The hosts' and tests' `packages.lock.json` gain the module, and CI (`CI=true`) restores in locked mode. The first template CI run failed the module cases on this, which local runs hadn't caught. The verify script now restores as a developer's machine would, and the generated README says to commit the updated lock files.
- **`ProjectReference Update` with a glob applies to references added later in the file,** so `dotnet reference add` from a post action needs no follow-up edit. The architecture tests' project-file reader skips `Update` items.
- **Using `dotnet new install <folder>` in the global hive** shadows the packaged template. Use `--debug:custom-hive <dir>` (with the option and its value as separate arguments) for development installs.

## Verification
- **`VERIFY_INFRA=1 eng/verify-template.sh`, all eight cases.** Every case built with 0 warnings and 0 errors, passed every test, built its scripts and ran their `--what-if`.
  - **Tests:** 157 in default, no-CI and skip-restore; 68 with no sample module, and in minimal; 91 in `modules`; 168 in `orders-modules`.
  - **Roles:** 9, or 8 without workflows.
  - **`aspire publish`:** dev and prod in every case.
  - **PSRule:** dev and prod passed in every `--ci github` case (default 132/140 resources; no sample module 127/135).
  - **actionlint:** clean.
  - **Module cases:**
    - the printed instructions held every line;
    - removing `builder.AddBillingWorker();` failed the Worker check, naming the line;
    - removing `BillingModule.Messaging,` failed the AppHost check.
  - **First run:** it found the emulator and Entra problems above. After the fixes, default, no-sample, modules and orders-modules ran again and passed. The other four cases had passed on the first run; the fixes change neither their build nor their tests, and only the Bicep their PSRule reads.
- **`template/tests`:** the five snapshot tests pass, and rerun stably once GUIDs are scrubbed.
- **`eng/negative-checks.sh`:** check 4 shows the new messages (`never calls ProbeModule.AddProbe. Add builder.AddProbe(); ...`). All checks still fail as they should, and the tree is restored.
- **Workflow lint:** actionlint is clean on `.github/workflows/template-ci.yml`.
- **Template CI on GitHub:** run 47180074667 passed all nine jobs (snapshots plus the eight cases; PSRule in the `--ci github` cases and actionlint in the cases with workflows), 5–9 minutes per job.

## Deferred

| Work | Dependency |
| --- | --- |
| A module added to a deployed environment (its app registration scopes, topic and job) | Phase 8 end-to-end run |
