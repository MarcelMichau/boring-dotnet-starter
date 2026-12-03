# Configuration & feature flags — v3, settled (2026-12-03)

> 2026-12-03 (approved): **runtime settings** added: values people change in App Configuration without a deploy, under `Runtime:`. They are refreshed, and an invalid edit is rejected while the app keeps the last valid value.
>
> 2026-12-03 (approved): App Configuration also holds **shared settings**, the settings more than one host reads. They come from repo files, the deploy writes them as an immutable App Configuration snapshot, and apps load them at startup. This replaces "App Configuration holds feature flags only".

Scope: where settings, secrets and feature flags live in each environment, how they're validated, how they change, and how code uses them.

## Settled decisions
- **Code-owned settings start in the repo** and are reviewed in PRs. **Host settings**, read by one host, live in that host's `appsettings.json` + `appsettings.{Environment}.json`. **Shared settings**, read by more than one host, live once in `config/shared.json` + `config/shared.{Environment}.json`.
- **App Configuration holds feature flags and shared settings.** Feature flags are toggled at runtime and never written by deployments. Shared settings are written only by deployments, as one **immutable snapshot per settings version**, and each app revision loads its own snapshot at startup without refreshing it.
- **Runtime settings are the exception: people own them, and they live only in App Configuration.** They hold values an operator changes without a deploy, are few, sit under the `Runtime:` prefix, refresh like flags, are never written by deployments, and keep their last valid value when an edit fails validation.
- **Where a setting goes** follows the decision order in "Where does a setting go?" below.
- **The MigrationService job writes the snapshot.** It runs inside the VNet with managed identity before any new API or Worker revision, through the existing `run-migrations` step (S05). If the write fails, the rollout stops before any revision changes.
- **Flag access**: dev's App Configuration store has public network access enabled with Entra-only auth (access keys disabled), so flags can be toggled from a laptop. Prod's store stays private; flags are toggled from a network connected to the prod VNet. → documented dev/prod difference.
- **Spike S19**: Azure Resource Management Private Link, to test whether both stores could stay private and still be managed through ARM/portal. If it works cleanly, dev can return to private-only.
- **Stale flags fail the build** once their `RemoveBy` date has passed.
- **Environment names**: apps run as `Dev` / `Prod` in Azure (`Development` locally, `Testing` in tests), so `appsettings.{Environment}.json` layering works natively.
- **Use Microsoft.FeatureManagement's documented capabilities wherever they exist** (reference: https://learn.microsoft.com/en-us/azure/azure-app-configuration/feature-management-dotnet-reference); custom code only where the library has no equivalent (listed under "Gaps we fill").

## Where does a setting go?
Three questions place a setting: **who knows the value**, **who changes it**, and **how fast a change must take effect**. Whether the value differs between environments doesn't decide anything. Every location already handles that: per-environment files, per-profile AppHost wiring, and one App Configuration store per environment.

Take the first answer that applies:
1. **Is it a secret?** → **Key Vault**. Never files, environment variables or App Configuration values.
2. **Is the value only known once the infrastructure exists** (endpoints, connection info, client IDs, managed identity IDs)? → **Wiring**: environment variables injected by the AppHost. Nobody types these values; the AppHost passes along what provisioning produced.
3. **Must someone outside the code change it, effective without a deploy?** → **App Configuration, people-owned.** Use a **feature flag** for on/off, rollout or targeting. Use a **runtime setting** for a value an operator tunes, such as notification recipients or a throttle during an incident (see "Runtime settings"). If business users should manage it through the product, it's **module data** (an admin endpoint, audited), not configuration.
4. **Otherwise the code owns it and it changes through a PR.** If one host reads it → **host setting** in that host's `appsettings.json` + `appsettings.{Environment}.json`. If more than one host reads it → **shared setting** in `config/shared*.json`, which becomes an App Configuration snapshot in Azure.

| Kind | Examples | Where it lives | Changed by | Takes effect |
|---|---|---|---|---|
| **Secrets** | None today | Key Vault, when the first one appears | Out of band | New revision |
| **Wiring** | Connection info, `AzureAd:ClientId`, App Configuration endpoint, managed identity client IDs | Environment variables injected by the AppHost | Deploy (infrastructure output) | New revision |
| **Feature flags** | `Orders.ExpressCheckout` | Azure App Configuration (Azure); `feature_management` section in config (local/tests) | People, at runtime | ~30s, no restart |
| **Runtime settings** | `Runtime:Orders:Notifications:Recipients` | Azure App Configuration, `Runtime:` prefix (Azure); host `appsettings.Development.json` / test config (local/tests) | People, at runtime | ~30s, no restart, `IRuntimeOptions<T>` (keeps last valid value) |
| **Shared settings** | Module options read by the API and the Worker (`Orders:ExpireUnpaidAfter`), `AzureMonitor:SamplingRatio` | `config/shared.json` + `config/shared.{Environment}.json` in the repo → App Configuration snapshot `shared-<hash>` (Azure); the files directly (local, tests) | PR + deploy | New revision (new snapshot) |
| **Host settings** | Rate limits, timeouts, `Api:Docs:Enabled`, `Audit:RetentionDays` (Worker) | The host's `appsettings.json` + `appsettings.{Environment}.json` in the repo | PR + deploy | New revision |

**Common mix-ups**
- **Hand-written values as environment variables.** The value ends up spread across AppHost code, outside the options files reviewers look at, and skips the per-environment layering and startup tests that cover the files. Environment variables carry only what provisioning produces.
- **Code-owned settings in App Configuration** "because they differ by environment". The files already do that, and a value edited in the portal drifts away from the repo.
- **Operator-owned values in files.** Changing a team mailbox shouldn't need a release.

## Shared settings: how they reach App Configuration
**Why deployments don't write key-values through ARM.** Access keys are disabled on both stores, and prod's store is private-only. In that setup, ARM-deployed key-values (Bicep `keyValues`) go through ARM's data-plane proxy. The proxy needs pass-through auth, private-link delegation **and an Azure Resource Management Private Link** associated at management-group scope. Dev's public store wouldn't need any of it, so dev and prod would also write settings differently. The VNet already has a writer with line of sight: the MigrationService job.

**Flow** (documented capability: [snapshots, "Deploy safely with snapshots"](https://learn.microsoft.com/en-us/azure/azure-app-configuration/concept-snapshots))
1. At publish time, the AppHost reads `config/shared.json` + `config/shared.{Dev|Prod}.json` and flattens them the way the JSON configuration provider does (`Section:Key`, arrays as `Section:0`). It hashes the sorted key-values (SHA-256, first 16 hex characters). The snapshot name is `shared-<hash>`.
2. The AppHost sets `SharedSettings__Snapshot=shared-<hash>` on the API, the Worker, every job and the MigrationService. A settings-only change therefore changes the environment, and every app gets a new revision.
3. Before applying migrations, the MigrationService job builds the same key-values from its own copy of the files and recomputes the name. A mismatch fails the job. If `shared-<hash>` already exists, the job does nothing. Otherwise it:
   1. writes the key-values under label `<hash>` (staging);
   2. creates snapshot `shared-<hash>` with filter `key=*`, `label=<hash>`, composition type `key` (`Azure.Data.AppConfiguration` `CreateSnapshotAsync`, waiting for completion);
   3. deletes the staging key-values, because the snapshot holds its own copy;
   4. archives `shared-*` snapshots older than the newest 10. Archived snapshots still work until the store's retention period expires them (default 7 days on Developer, 30 days on Standard).
4. At startup, apps call `SelectSnapshot(SharedSettings:Snapshot)` next to `UseFeatureFlags()`. The App Configuration source is added in `Starter.ServiceDefaults`, so every host gets the same shared settings.

**Why snapshots and not a label per version:** a snapshot can't be edited or deleted, even by Data Owner. Archiving expires old snapshots on its own, with no cleanup code. Each snapshot is one named configuration per release that can be compared in the portal. Because each revision references its own snapshot, rolling back to an older revision (within the last 10 deploys) also rolls back its settings. A bad value fails `ValidateOnStart` in the new revision, and the previous revision keeps serving with its own snapshot.

**Limits:** 1 MB per snapshot. Total snapshot storage is 500 MB on Developer (dev) and 1 GB on Standard (prod). Snapshots can't be purged, only archived and expired.

## Environment names
| Where | `ASPNETCORE_ENVIRONMENT` / `DOTNET_ENVIRONMENT` | Settings file |
|---|---|---|
| Local (`aspire run`) | `Development` | `appsettings.Development.json` |
| Tests | `Testing` | `appsettings.Testing.json` + per-test overrides |
| dev | `Dev` | `appsettings.Dev.json` |
| prod | `Prod` | `appsettings.Prod.json` |

- File names are case-sensitive on Linux; the AppHost sets the exact casing.
- `IsDevelopment()` / `IsProduction()` / `IsEnvironment()` are **banned outside Hosts** (BannedApiAnalyzers). Behaviour differences come from settings, never environment-name checks.

## Configuration sources (lowest → highest precedence)
1. `appsettings.json` — shared defaults.
2. `appsettings.{Environment}.json` — per-environment overrides, reviewed in PRs.
3. User secrets — `Development` only.
4. Environment variables — wiring from the AppHost.
5. Shared settings: in Azure, App Configuration snapshot `SharedSettings:Snapshot` (`SelectSnapshot`, loaded once at startup). Locally and in tests, `config/shared.json` + `config/shared.{Environment}.json` as JSON sources in the same position. Added by `Starter.ServiceDefaults`.
6. Runtime settings: in Azure, App Configuration key-values under `Runtime:` (`Select("Runtime:*")`, refreshed). Locally and in tests, the `Runtime:` section of `appsettings.Development.json` / test configuration.
7. Azure App Configuration feature flags (`UseFeatureFlags()`, refreshed). Dev and prod only.

- **A key is either a host setting or a shared setting, never both.** An architecture test fails when a key appears in `config/shared*.json` and in any host's `appsettings*.json`. Precedence between the two kinds therefore never matters.
- The shared files sit at the repo root and are linked into each host's output, so locally and in tests every host reads the same files. In Azure only the MigrationService reads them, to write the snapshot.

## Options pattern (host and shared settings)
- Each module owns an options class bound to its section: `OrdersOptions` ← `Orders`. Binding is the same whether the section comes from a host's files or from the shared snapshot.
- Data annotations + the **source-generated validator** (`[OptionsValidator]`) + `.ValidateOnStart()`. A bad value fails startup → the new revision never becomes healthy → the previous one keeps serving.
- Code takes `IOptions<T>`; settings are fixed per revision.
- Architecture test: every `*Options` class has a validator registered with `ValidateOnStart`.

## Feature flags — built on Microsoft.FeatureManagement
**Packages**: `Microsoft.FeatureManagement` (all hosts), `Microsoft.FeatureManagement.AspNetCore` (API), App Configuration provider via Aspire's `Aspire.Microsoft.Extensions.Configuration.AzureAppConfiguration` (managed identity), `Microsoft.Azure.AppConfiguration.AspNetCore` for the refresh middleware. The MigrationService writes the shared-settings snapshot with `Azure.Data.AppConfiguration`. Aspire has no client integration for it, so the job creates the `ConfigurationClient` itself with `DefaultAzureCredential`, the credential Aspire's provider integration uses (phase 4).

**Registration** (in `Starter.Modularity`, shared by API and Worker)
```csharp
builder.Services
    .AddFeatureManagement()                          // reads the feature_management section
    .WithTargeting<EntraTargetingContextAccessor>(); // TargetingFilter + our claims mapping
```
- `IgnoreMissingFeatureFilters` stays **off**: a flag that references an unregistered filter throws, so misconfiguration is loud.

**Schema**: the **Microsoft Feature Management schema** (`feature_management` → `feature_flags`) everywhere — App Configuration's feature manager writes it, and local/test config uses it too. The legacy `.NET` `FeatureManagement` schema is not used (no variants or telemetry since v4). Flag names must not contain `:`.

```json
// appsettings.Development.json
{
  "feature_management": {
    "feature_flags": [
      { "id": "Orders.ExpressCheckout", "enabled": true }
    ]
  }
}
```

**Evaluating flags**
- Inject **`IVariantFeatureManagerSnapshot`** in request-scoped code (endpoints, handlers): it caches each flag's state for the request, so a flag can't flip halfway through one request. Background code uses `IVariantFeatureManager`.
- `IsEnabledAsync(OrdersFeatures.ExpressCheckout)` for on/off; `GetVariantAsync(...)` when a flag has variants.
- Built-in filters available to flags without code: `Microsoft.Targeting`, `Microsoft.Percentage`, `Microsoft.TimeWindow` (incl. recurrence), with `requirement_type` `Any` / `All`.
- Swapping implementations per variant: `.WithVariantService<T>(flag)` + `[VariantServiceAlias("…")]`, resolved through `IVariantServiceProvider<T>`.

**Targeting** (`Microsoft.Targeting`: users, groups, rollout percentages, exclusions)
- The library's default ASP.NET Core accessor (`DefaultHttpTargetingContextAccessor`) uses `Identity.Name` and role claims, which for Entra tokens would target on display names. So we register the library's extension point with our own accessor:
  - `UserId` = `oid` claim (stable object ID; works for users and service callers).
  - `Groups` = `groups` claim (Entra security groups) + `roles` claim (app roles, so a flag can target a calling service).
- Worker code that knows who initiated a message passes a `TargetingContext` explicitly (contextual evaluation); otherwise flags are evaluated without user context (on/off, percentage, time window).

**Telemetry**
- Per-flag `"telemetry": { "enabled": true }` makes the library emit a `FeatureFlag` event on the current `Activity` via the `Microsoft.FeatureManagement` `ActivitySource`.
- ServiceDefaults adds that source to OpenTelemetry tracing (`.AddSource("Microsoft.FeatureManagement")`), so evaluations appear on the request's trace in Application Insights through the Azure Monitor distro. (The separate `Microsoft.FeatureManagement.Telemetry.ApplicationInsights` package targets the classic Application Insights SDK, which the template doesn't use.)

**Refresh**
- Flags refresh on the default 30-second interval. Shared settings don't refresh: a snapshot never changes, and a new snapshot arrives with a new revision.
- API: `app.UseAzureAppConfiguration()` (request-driven refresh).
- Worker: a small `BackgroundService` calls `IConfigurationRefresher.TryRefreshAsync()` on the same interval, since no requests trigger refresh there.

**Endpoints**
- Gating a whole endpoint on a flag: the library's `[FeatureGate]` / `IDisabledFeaturesHandler` cover MVC and Razor Pages, but no minimal API gate is documented. We add one small endpoint filter, `.RequireFeature(flag)`, that evaluates via `IVariantFeatureManagerSnapshot` and returns 404 when off — same behaviour as the library's default disabled handler.

**Lifecycle**
- Names `<Module>.<Feature>`, declared as constants in the module with owner and removal date:
  ```csharp
  internal static class OrdersFeatures
  {
      [FeatureFlag(Owner = "orders-team", RemoveBy = "2027-03-31")]
      public const string ExpressCheckout = "Orders.ExpressCheckout";
  }
  ```
- **A missing flag is off.** Code must be correct with the flag off; deploys never depend on a flag existing. (Verified by a test, since the reference doesn't state this behaviour.)
- Flags are **not created or changed by deployments**, so a deploy can't silently revert a runtime toggle.
- **Architecture test fails the build** when a flag's `RemoveBy` date has passed, or when a flag constant lacks `Owner` / `RemoveBy`.
- Removal order: delete the code path → deploy → delete the flag from App Configuration.

**Gaps we fill (library has no equivalent)**
1. `EntraTargetingContextAccessor` — claims mapping (via the library's `WithTargeting<T>()` extension point).
2. `.RequireFeature(flag)` — minimal API endpoint gate.
3. `[FeatureFlag(Owner, RemoveBy)]` + architecture test — lifecycle / stale-flag detection.
4. Worker refresh loop — background refresh trigger (also refreshes runtime settings).
5. Shared-settings snapshot writer in the MigrationService (flatten, hash, write, snapshot, archive) and the matching hash in the AppHost. The service has snapshots but no "import files as a snapshot" deploy step that works against a private store.
6. `AddRuntimeOptions<T>` / `IRuntimeOptions<T>` — last-valid-value fallback for runtime settings (see "Runtime settings").

## Runtime settings

**What they are.** Values that people outside the code own and change without a deploy, such as notification recipients or an operational throttle. Flags answer "is this on, and for whom?". Runtime settings answer "what value right now?". They are meant to be few. Most settings stay code-owned, in files.

**Not for:** secrets (Key Vault), values that must change together with a code release (host or shared settings), wiring, or data business users manage in the product (module data).

**Storage and ownership**
- Unlabelled key-values under the `Runtime:` prefix in each environment's App Configuration store, for example `Runtime:Orders:Notifications:Recipients:0`. The prefix marks them in the store and in code. The provider loads them with `Select("Runtime:*")`, next to `SelectSnapshot(...)` and `UseFeatureFlags()`. The prefixes don't overlap, so precedence doesn't matter.
- **Written by people, never by deployments**, like flags. The same people and the same access path: App Configuration Data Owner (dev: the team, from a laptop; prod: the ops group, from a network connected to the prod VNet). A deploy therefore can't overwrite an operator's change.
- A missing key means the code default: the options class's property initializer. The app must be correct with no runtime keys in the store at all, so a fresh environment works before anyone sets a value.
- A revision rollback doesn't roll back runtime settings. That is intended: they belong to the environment, not to a release.

**Refresh**
- `ConfigureRefresh(refresh => refresh.RegisterAll())` on the `Runtime:*` selection with the same 30-second interval, driven by the existing triggers (API middleware, Worker refresh loop). `RegisterAll` checks only key-value selections for changes; snapshot selections have no change detection (provider 8.6.1 source, verified in phase 4). A detected change reloads every selection, the snapshot included, which returns the same values.

**Code**
- Each runtime setting is an options class named `*RuntimeOptions`, registered with one helper, `AddRuntimeOptions<T>(section)`, and bound to its `Runtime:<Module>:…` section with the source-generated validator.
- **Validation keeps the last valid value.** The options library alone would throw `OptionsValidationException` every time an invalid value is read after a refresh. A portal typo would then fail requests with 500s and fail Worker messages until they dead-letter. Instead:
  - At startup, an invalid value fails the revision (`ValidateOnStart`), like other options. The previous revision keeps serving.
  - On refresh, the helper binds and validates the new section. A valid value replaces the current one. An invalid value is rejected: the app keeps the last valid value, logs a warning that names the key and the validation errors, and increments `starter.runtime_settings.rejected` (dimension: options type). Each edit is applied or rejected once: the helper processes the section only when its own key-values changed, because one reload raises several change notifications.
  - Alert #10 ("Runtime setting rejected": counter > 0, Sev3 in prod and dev) links to the runbook. The fix is to correct the value in the store. Until then the app keeps working on the old value.
- Code reads `IRuntimeOptions<T>.CurrentValue` (our interface, the same shape as `IOptionsMonitor<T>`), reading it once per operation. Reading `IOptions<T>`, `IOptionsMonitor<T>` or `IOptionsSnapshot<T>` of a runtime options class would bypass the fallback.

**Visibility and audit**
- App Configuration resource logs (`Audit` category, to verify) go to the environment's Log Analytics workspace, so a change shows who made it and when.
- `docs/runbooks.md` lists every runtime setting: key, owner, allowed values and what changing it does.

**Local and tests:** values come from the host's `appsettings.Development.json` or test configuration under the same `Runtime:` section, and tests can change them at runtime through the configuration to exercise `IRuntimeOptions<T>` and its fallback.

**Rules (tests and analyzers)**
- Architecture test: every `*RuntimeOptions` class is registered through `AddRuntimeOptions<T>`, and no constructor or endpoint parameter takes `IOptions<T>`, `IOptionsMonitor<T>` or `IOptionsSnapshot<T>` of one.
- Unit test: an invalid refreshed value is rejected, the previous value stays, and the warning and counter are emitted.
- Architecture test: `Runtime:` keys appear only in `appsettings.Development.json` and `appsettings.Testing.json`, never in `appsettings.Dev/Prod.json` or `config/shared*.json`. In Azure the store is their only source.

**Gap we fill:** `AddRuntimeOptions<T>` / `IRuntimeOptions<T>`, which keep the last valid value on refresh. The options library validates on access and has no keep-last-good behaviour. Binding, validators and App Configuration refresh remain the library's.

**Personal data:** prefer team mailboxes and distribution lists to personal addresses. Runtime values that hold personal data are redacted in logs like other classified data.

## Secrets (when needed)
- None in the template — Azure dependencies use managed identity; Entra apps have no client secrets.
- When a third-party secret appears: Key Vault, loaded with Aspire's `AddAzureKeyVaultSecrets`, bound to options. Never in `appsettings*.json`, `config/shared*.json`, App Configuration plain values or snapshots, or GitHub secrets for runtime use.

## Local emulator
- The App Configuration emulator is available via Aspire's `RunAsEmulator()` for anyone who wants to exercise the provider locally; not on by default (flags come from `appsettings.Development.json`, shared settings from `config/shared*.json`).

## Tests
- Integration/system tests set flags through test configuration (`feature_management:feature_flags`), and run with a flag on and off where it matters.
- A test asserts that an undefined flag evaluates to off.
- Architecture tests: options validated on start; flag constants have `Owner` + `RemoveBy` and none are past due; no `IsDevelopment()` outside Hosts (analyzer); no key in both `config/shared*.json` and a host's `appsettings*.json`.
- Startup test per host: the app starts with `appsettings.Dev.json` + `config/shared.Dev.json` and with `appsettings.Prod.json` + `config/shared.Prod.json`, plus fake wiring values.
- Unit tests (`Starter.BuildingBlocks.Tests`): the AppHost and the MigrationService compute the snapshot name with the same `SharedSettings` code; the name depends only on the key-values; flattening matches the JSON configuration provider. An environment with no shared settings has no snapshot: the AppHost sets no `SharedSettings__Snapshot` and the job writes nothing.
- Phase 4 verifies in Azure (dev) that the job creates the snapshot over the private endpoint, that a settings-only change creates new revisions, and that an older revision still reads its own snapshot.
