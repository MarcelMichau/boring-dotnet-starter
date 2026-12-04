# Phase 7b — Simplifications before phase 8

- **Date**: 2026-12-04
- **Why**: a review after phase 7 asked what to design differently, simplify or drop. Five areas carried complexity
  that the template didn't need. The user approved all five after a grilling session (Q1–Q20). They're recorded as one
  dated entry at the top of `docs/design/decisions.md`, with the design docs updated.
- **Done means**: every area is built, tested and documented; `VERIFY_INFRA=1 eng/verify-template.sh` passes all eight
  cases; the snapshot tests are updated; `eng/negative-checks.sh` shows the changed rules failing; template CI is green.

## What landed

### 1. Shared settings in the AppHost (Q1, Q2, Q8, Q17–Q19)
- **Where they live.** The AppHost's `appsettings.json` has a `SharedSettings` section. The base values apply
  everywhere, and the overlays under `SharedSettings:Environments:<Development|Testing|Dev|Prod>` apply in that app
  environment. `AzureMonitor:SamplingRatio` moved there from `config/shared.Dev.json`, under the Dev overlay.
- **How they reach the apps.** `SharedSettings.For(configuration, environment)` in ServiceDefaults merges the base
  values with the overlay and flattens them. The AppHost's `WithSharedSettings` sets each key as an environment variable
  on the API, the Worker, the MigrationService, the smoke test and every job, locally and in Azure.
- **Tests.** `Starter.Testing` links the AppHost's `appsettings.json` into each test output as
  `Starter.AppHost.appsettings.json`. `AppHostSettings.SharedFor(environment)` gives `ApiFactory` the `Testing` values
  and gives `HostCapture` the values for the environment under test, so the Dev and Prod startup tests validate what
  Azure gets.
- **Removed:**
  - `config/`;
  - the ServiceDefaults file linking;
  - `SharedSettingsSnapshot.cs` and the snapshot hashing, naming and staging;
  - `SharedSettings__Snapshot`;
  - `AddServiceDefaults(sharedSettingsFromFiles:)`;
  - the `Azure.Data.AppConfiguration` package;
  - all of the MigrationService's App Configuration access, which was Data Owner (Q1).
- **Rules.**
  - "Never both" now compares the AppHost's section (base and every overlay) with every host's `appsettings*.json`.
  - A new rule rejects an overlay named after an unknown environment.
  - The runtime-settings rule also covers shared keys.

### 2. No Redis (Q3)
- **Removed:**
  - Azure Managed Redis and its private endpoint;
  - the NSG rule for port 10000;
  - `RedisHighAvailability`;
  - the Redis packages;
  - the Redis health check.
- **Kept:** `AddApplicationCache()` registers an in-memory HybridCache.
- **Documented:** the generated README's "Caching" section lists the three steps to add a Redis L2.

### 3. The free-delivery threshold (Q4, Q9, Q20)
- **The setting.** `OrdersRuntimeOptions` binds `Runtime:Orders` and holds `FreeDeliveryThreshold`
  (`[Range(0, 1000000)]`, code default 500). The API's `appsettings.Development.json` sets it to 100.
- **Placement.** `PlaceOrderHandler` reads `IRuntimeOptions<OrdersRuntimeOptions>` once per request.
  `Order.Place(..., freeDeliveryThreshold, now)` stores `FreeDelivery = Total >= threshold` on the order.
- **Schema and API.** Migration `AddFreeDelivery` adds a `bit` column. `OrderResponse.freeDelivery` is in
  `openapi/v1.json`. `OrderPlacedV1` is unchanged.
- **Runbook.** The runtime-settings table lists the setting. The row is a Markdown conditional: with
  `--sample-module false` the table still says "None yet".

### 4. The module catalog (Q5, Q10–Q13)
- **`IModule`** (in `Starter.Modularity`) has:
  - `Name`, `Messaging`, `Permissions`, and `Jobs` (default empty);
  - `AddApi`, `MapApi`, `AddWorker` and `AddMigrations`, with no default;
  - `AddJob` (default throws) and, with `--workflows`, `AddWorkflows` (default empty).
- **`src/Modules/Starter.Modules`** (layer `ModuleCatalog`) holds `ModuleCatalog.All`, plus the derived `Messaging`,
  `Jobs` and `Permissions` lists.
- **The hosts and the AppHost** reference only the catalog and loop over it. The hosts' `Program.cs` files and
  `WorkerJobs.cs` have no module conditionals any more, and the AppHost's `Modules.cs` is gone.
- **`OrdersModule`** is a `public sealed class : IModule`. The `boring-module` template's module follows the same
  shape.
- **`boring-module`** has one add-reference post action, to the catalog, and prints one line: the fully qualified
  `new Acme.Shop.Billing.BillingModule(),`.
- **The registration rules** (`RegistrationRuleTests`, rewritten) now check:
  - every module project in the `.slnx` is referenced by the catalog;
  - every module assembly has exactly one public `IModule`, listed exactly once, with a unique name;
  - no host project references a module directly.

  They read project files and use reflection; they no longer parse source text.
- **The dependency rules** now say hosts may reference the catalog but not modules, and only hosts may reference the
  catalog.
- **`ConventionRuleTests`**: rules 13 and 15 read the modules' messaging and jobs from the catalog.
- **`eng/register-module.py`** inserts the catalog line.
- **`eng/verify-template.sh`** checks that line in the printed instructions, and that removing it fails the
  architecture tests with the message naming it.

### 5. Contracts and the platform split (Q6, Q7, Q14, Q15)
- **Contracts.** `IIntegrationEvent` is in `Starter.SharedKernel`, and the `.Contracts` projects reference only
  SharedKernel. Rule 3 now allows the BCL and SharedKernel only.
- **`Starter.Platform`** (layer `Platform`, hosts only) takes:
  - `ApiPlatform`, `ApiDocs`, `ApiOptions` and `Caching`;
  - `FeatureFlagHosting`: `AddFeatureFlags`, `UseAppConfigurationRefresh`, the Entra targeting accessor and the
    Worker's refresh loop;
  - `PlatformDbContext` and its migrations, `IdempotencyCleanup`, and `SqlIdempotencyStore`;
  - `PlatformDatabase` (`AddPlatformDatabase` and `AddPlatformMigrations`);
  - `RuntimeRoleMembers` (`EnsureMembersAsync`, `AppPrincipal`, `DatabaseOptions`);
  - `AuditMaintenance` and `PlatformJobs`.
- **`Starter.Modularity`** keeps what module code calls. It no longer references Scalar, OpenAPI, Asp.Versioning,
  App Configuration or HybridCache. It now references `Starter.Messaging`, for `IModule.Messaging`.
- **Idempotency.** `RequireIdempotencyKey` keeps the filter. It talks to the new `IIdempotencyStore`, which is scoped
  and remembers the key it claimed. The claim, lease and takeover logic moved unchanged into `SqlIdempotencyStore`.
- **New rule 11:** only hosts reference `Starter.Platform`. Rule 4 also stops Platform from referencing modules or the
  catalog.

## Choices inside the agreed design
- **Not every `IModule` hook has a default** (a refinement of Q11). The API, Worker and migration hooks have none,
  because every module has endpoints, an outbox relay and a schema, so a forgotten hook is a compile error. Only jobs
  and workflows are optional.
- **The catalog line is fully qualified** (`new Acme.Shop.Billing.BillingModule(),`), so it needs no `using` and is a
  single line to paste.
- **Two module internals became public entry points** that `Starter.Platform` uses, rather than adding
  `InternalsVisibleTo`:
  - `TokenActor.From(ClaimsPrincipal)`, the claims-to-actor mapping, which `CurrentActor` uses too;
  - `AuditTrail.JsonTypeInfoResolver`.
- **The verify script's missing-line probe** removes only the catalog line, which is the mistake people make. A missing
  catalog reference with the line still present doesn't compile.
- **`FeatureFlags` keeps its name in Modularity** (`RequireFeature`). The host side is `FeatureFlagHosting`, to avoid two
  `FeatureFlags` classes.

## Findings
- **Rules 13 and 15 would have passed vacuously.** They read `OrdersModule.Messaging` and `.Jobs` as static properties
  by reflection, and with instance members they would have found nothing. They now read the catalog.
- **Environment variables carry the JSON text.** `SamplingRatio: 1.0` is published as `'1.0'`, the same string the
  JSON provider produced, so binding is unchanged.
- **`dotnet sln add` still refuses a project whose references are already in a solution folder** without
  `--include-references false` (dotnet/sdk#53825). `Starter.Platform` was added to the `.slnx` by hand.

## Verification
- **`VERIFY_INFRA=1 eng/verify-template.sh`, all eight cases.** Every case built with 0 warnings and 0 errors, passed
  every test, built its scripts and ran their `--what-if`.
  - **Tests:** 167 in default, no-CI and skip-restore; 163 with no workflows; 71 with no sample module, and in
    minimal; 94 in `modules`; 178 in `orders-modules`.
  - **`aspire publish`:** dev and prod in every case.
  - **PSRule:** dev and prod passed in every `--ci github` case. Default: 122 resources in dev and 130 in prod, down
    from 132 and 140 without Redis and its private endpoint.
  - **actionlint:** clean.
  - **Module cases:** the printed instructions held the catalog line, and removing it failed the architecture tests with
    "`Acme.Shop.Billing.BillingModule` isn't in `ModuleCatalog.All`. Add `new Acme.Shop.Billing.BillingModule(),` ...".
  - **First run:** the three `--workflows false` cases failed. A `using Starter.Platform` had landed inside the Worker's
    `//#if (workflows)` block. After the fix those three passed, and the other five had passed on the first run.
- **`aspire publish` (dev, in the template):** `AzureMonitor__SamplingRatio` is on the API, the Worker, the migration job
  and all six jobs, and the migration job has no App Configuration reference.
- **In the template content:**
  - 45 architecture tests, 13 building-block tests, 9 contract tests and 19 Orders unit tests pass;
  - 73 Orders integration tests pass: 69 before, plus 4 for the free-delivery threshold, including a runtime edit and
    two rejected edits.
  - The OpenAPI document didn't change with the platform split.
- **`eng/negative-checks.sh`:** every check fails as it should, including the rewritten checks 4, 5 and 5b (a module
  not referenced by the catalog, not listed, a public non-entry type, a host referencing a module directly) and check
  11 (a shared key also in a host's file). Check 7 needed a fix: `OrdersModule.cs` now already has
  `using Starter.Modularity;`, and the duplicate the script added stopped the build. The tree was restored after every
  check.
- **`template/tests`:** the five snapshot tests pass with the updated snapshots.

## Deferred

| Work | Dependency |
| --- | --- |
| Shared settings as environment variables on deployed revisions: a settings-only change rolls every app; a rollback restores the old values | Phase 8 end-to-end run |
| The MigrationService running without App Configuration access in Azure | Phase 8 |
| The free-delivery threshold edited in dev's App Configuration, and an invalid edit raising alert #10 | Phase 8 |
