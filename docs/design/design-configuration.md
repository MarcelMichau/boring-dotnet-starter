# Configuration & feature flags — v3, settled (2026-12-03)

> 2026-12-03 (approved): **runtime settings** added: values people change in App Configuration without a deploy, under `Runtime:`. They are refreshed, and an invalid edit is rejected while the app keeps the last valid value.
>
> 2026-12-04 (approved): **shared settings move into the AppHost.** They live in the AppHost's `appsettings.json` (`SharedSettings`, with one overlay per app environment), and the AppHost sets them as environment variables on every app and job, locally and in Azure. This replaces `config/shared*.json` and the App Configuration snapshot: the files were already in every image, prod had no shared settings, the snapshot's rollback stopped working after 10 deploys plus the retention period, and writing it gave the migration job Data Owner, which can also write flags and runtime settings. App Configuration holds only people-owned values again, and the MigrationService has no App Configuration access.
>
> 2026-12-03 (approved, superseded 2026-12-04): App Configuration also holds **shared settings**, the settings more than one host reads. They come from repo files, the deploy writes them as an immutable App Configuration snapshot, and apps load them at startup. This replaces "App Configuration holds feature flags only".

Scope: where settings, secrets and feature flags live in each environment, how they're validated, how they change, and how code uses them.

## Settled decisions
- **Code-owned settings start in the repo** and are reviewed in PRs. **Host settings**, read by one host, live in that host's `appsettings.json` + `appsettings.{Environment}.json`. **Shared settings**, read by more than one host, live once in the AppHost's `appsettings.json` under `SharedSettings`, with an overlay per app environment.
- **App Configuration holds only people-owned values**: feature flags and runtime settings. Deployments never write it.
- **Shared settings reach the apps as environment variables from the AppHost**, locally and in Azure. They are part of each revision, so a settings-only change gives every app a new revision, and a rollback restores the revision's own values for as long as the revision exists.
- **Runtime settings are the exception: people own them, and they live only in App Configuration.** They hold values an operator changes without a deploy, are few, sit under the `Runtime:` prefix, refresh like flags, are never written by deployments, and keep their last valid value when an edit fails validation.
- **Where a setting goes** follows the decision order in "Where does a setting go?" below.
- **Flag access**: dev's App Configuration store has public network access enabled with Entra-only auth (access keys disabled), so flags can be toggled from a laptop. Prod's store stays private; flags are toggled from a network connected to the prod VNet. → documented dev/prod difference.
- **Spike S19**: Azure Resource Management Private Link, to test whether both stores could stay private and still be managed through ARM/portal. If it works cleanly, dev can return to private-only.
- **Stale flags fail the build** once their `RemoveBy` date has passed.
- **Environment names**: apps run as `Dev` / `Prod` in Azure (`Development` locally, `Testing` in tests), so `appsettings.{Environment}.json` layering works natively.
- **Use Microsoft.FeatureManagement's documented capabilities wherever they exist** (reference: https://learn.microsoft.com/en-us/azure/azure-app-configuration/feature-management-dotnet-reference); custom code only where the library has no equivalent (listed under "Gaps we fill").

## Where does a setting go?
Three questions place a setting: **who knows the value**, **who changes it**, and **how fast a change must take effect**. Whether the value differs between environments doesn't decide anything. Every location already handles that: per-environment files, per-profile AppHost wiring, and one App Configuration store per environment.

Take the first answer that applies:
1. **Is it a secret?** → **Key Vault**. Never repository files, environment variables or App Configuration values. Development-only provider keys may use the dedicated user-secrets store below.
2. **Is the value only known once the infrastructure exists** (endpoints, connection info, client IDs, managed identity IDs)? → **Wiring**: environment variables injected by the AppHost. Nobody types these values; the AppHost passes along what provisioning produced.
3. **Must someone outside the code change it, effective without a deploy?** → **App Configuration, people-owned.** Use a **feature flag** for on/off, rollout or targeting. Use a **runtime setting** for a value an operator tunes, such as notification recipients or a throttle during an incident (see "Runtime settings"). If business users should manage it through the product, it's **module data** (an admin endpoint, audited), not configuration.
4. **Otherwise the code owns it and it changes through a PR.** If one host reads it → **host setting** in that host's `appsettings.json` + `appsettings.{Environment}.json`. If more than one host reads it → **shared setting** in the AppHost's `SharedSettings` section, which the AppHost forwards to every app and job.

| Kind | Examples | Where it lives | Changed by | Takes effect |
|---|---|---|---|---|
| **Secrets** | None today | Key Vault, when the first one appears | Out of band | New revision |
| **Wiring** | Connection info, `AzureAd:ClientId`, App Configuration endpoint, managed identity client IDs | Environment variables injected by the AppHost | Deploy (infrastructure output) | New revision |
| **Feature flags** | `Orders.ExpressCheckout` | Azure App Configuration (Azure); `feature_management` section in config (local/tests) | People, at runtime | ~30s, no restart |
| **Runtime settings** | `Runtime:Orders:FreeDeliveryThreshold` (the sample) | Azure App Configuration, `Runtime:` prefix (Azure); host `appsettings.Development.json` / test config (local/tests) | People, at runtime | ~30s, no restart, `IRuntimeOptions<T>` (keeps last valid value) |
| **Shared settings** | Module options read by the API and the Worker (`Orders:ExpireUnpaidAfter`), `AzureMonitor:SamplingRatio` | The AppHost's `appsettings.json`: `SharedSettings` + `SharedSettings:Environments:<Environment>`, set as environment variables on every app and job; tests load the same file | PR + deploy | New revision |
| **Host settings** | Rate limits, timeouts, `Api:Docs:Enabled`, `Audit:RetentionDays` (Worker) | The host's `appsettings.json` + `appsettings.{Environment}.json` in the repo | PR + deploy | New revision |

**Common mix-ups**
- **Hand-written values as environment variables.** The value ends up spread across AppHost code, outside the options files reviewers look at, and skips the per-environment layering and startup tests that cover the files. Environment variables carry only what provisioning produces, plus the shared settings the AppHost forwards from its reviewed `appsettings.json`.
- **Code-owned settings in App Configuration** "because they differ by environment". The files already do that, and a value edited in the portal drifts away from the repo.
- **Operator-owned values in files.** Changing a team mailbox shouldn't need a release.

## Shared settings: how they reach the apps
**Where they live.** The AppHost's `appsettings.json`:

```jsonc
"SharedSettings": {
  "Orders": { "ExpireUnpaidAfter": "1.00:00:00" },          // base: every environment
  "Environments": {
    "Dev": { "AzureMonitor": { "SamplingRatio": 1.0 } }     // overlay: app environment Dev only
  }
}
```

Overlays are named after the app environment (`Development`, `Testing`, `Dev`, `Prod`), the same names as the hosts' `appsettings.{Environment}.json`. They aren't the AppHost's own `appsettings.{Environment}.json` because the AppHost's environment name under `aspire deploy --environment dev` doesn't reliably match the files' casing, and tests run as `Testing`, which has no AppHost profile.

**Flow**
1. `SharedSettings.For(configuration, environment)` in `Starter.ServiceDefaults` takes the base values, applies the environment's overlay, and flattens the result like configuration keys (`Section:Key`, arrays as `Section:0`).
2. The AppHost calls it with `profile.AppEnvironment` and sets each key as an environment variable (`Orders__ExpireUnpaidAfter`) on the API, the Worker, the MigrationService and every job (`Compute.WithSharedSettings`), locally and in Azure.
3. `Starter.Testing` links the AppHost's `appsettings.json` into the test output. `ApiFactory` loads the shared settings for `Testing`, and the architecture tests' `TestHosts` helper loads the shared settings for the environment under test. The Dev and Prod startup tests therefore validate exactly what Azure gets. System tests run the real AppHost, which forwards them itself.

**What this gives up:** a host started without the AppHost (`dotnet run` on the API alone, or its image by hand) has no shared settings, and `ValidateOnStart` names the missing ones. The values are visible on each container app in the portal, which is fine: secrets never go here.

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
4. Environment variables — wiring and shared settings from the AppHost (in tests, the same shared settings as test configuration in this position).
5. Runtime settings: in Azure, App Configuration key-values under `Runtime:` (`Select("Runtime:*")`, refreshed). Locally and in tests, the `Runtime:` section of `appsettings.Development.json` / test configuration.
6. Azure App Configuration feature flags (`UseFeatureFlags()`, refreshed). Dev and prod only.

- **A key is either a host setting or a shared setting, never both.** An architecture test fails when a key appears in the AppHost's `SharedSettings` (base or any overlay) and in any host's `appsettings*.json`. Environment variables override the files silently, so a key in both places would hide the file's value.
- **An overlay is named after an app environment.** An architecture test fails on any other name, which would never apply.

## Options pattern (host and shared settings)
- Each module owns an options class bound to its section: `OrdersOptions` ← `Orders`. Binding is the same whether the section comes from a host's files or from the shared settings.
- Data annotations + the **source-generated validator** (`[OptionsValidator]`) + `AddOptionsWithValidateOnStart<TOptions, TValidator>()`. A bad value fails startup → the new revision never becomes healthy → the previous one keeps serving.
- Code takes `IOptions<T>`; settings are fixed per revision.
- Architecture test: every `*Options` class has a validator registered for startup validation.

## Feature flags — built on Microsoft.FeatureManagement
**Packages**: `Microsoft.FeatureManagement` (all hosts), `Microsoft.FeatureManagement.AspNetCore` (API), App Configuration provider via Aspire's `Aspire.Microsoft.Extensions.Configuration.AzureAppConfiguration` (managed identity), `Microsoft.Azure.AppConfiguration.AspNetCore` for the refresh middleware.

**Registration** (in `Starter.Platform`, shared by API and Worker; modules use only `RequireFeature` and `[FeatureFlag]` from `Starter.Modularity`)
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
- Flags refresh on the default 30-second interval. Shared settings don't refresh: they arrive with a new revision.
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
5. `AddRuntimeOptions<T>` / `IRuntimeOptions<T>` — last-valid-value fallback for runtime settings (see "Runtime settings").

## Runtime settings

**What they are.** Values that people outside the code own and change without a deploy, such as notification recipients or an operational throttle. Flags answer "is this on, and for whom?". Runtime settings answer "what value right now?". They are meant to be few. Most settings stay code-owned, in files.

**Not for:** secrets (Key Vault), values that must change together with a code release (host or shared settings), wiring, or data business users manage in the product (module data).

**Storage and ownership**
- Unlabelled key-values under the `Runtime:` prefix in each environment's App Configuration store, for example `Runtime:Orders:FreeDeliveryThreshold`. The prefix marks them in the store and in code. The provider loads them with `Select("Runtime:*")`, next to `UseFeatureFlags()`.
- **Written by people, never by deployments**, like flags. The same people and the same access path: App Configuration Data Owner (dev: the team, from a laptop; prod: the ops group, from a network connected to the prod VNet). A deploy therefore can't overwrite an operator's change.
- A missing key means the code default: the options class's property initializer. The app must be correct with no runtime keys in the store at all, so a fresh environment works before anyone sets a value.
- A revision rollback doesn't roll back runtime settings. That is intended: they belong to the environment, not to a release.

**Refresh**
- `ConfigureRefresh(refresh => refresh.RegisterAll())` on the `Runtime:*` selection with the same 30-second interval, driven by the existing triggers (API middleware, Worker refresh loop).

**Code**
- Each runtime setting is an options class named `*RuntimeOptions`, registered with one helper, `AddRuntimeOptions<T, TValidator>(section, static (section, options) => section.Bind(options))`, and bound to its `Runtime:<Module>:…` section with the source-generated validator. The bind lambda sits at the call site, where the type is concrete, so the configuration binding generator replaces it with generated code (it can't bind a generic type inside the helper).
- **Validation keeps the last valid value.** The options library alone would throw `OptionsValidationException` every time an invalid value is read after a refresh. A portal typo would then fail requests with 500s and fail Worker messages until they dead-letter. Instead:
  - At startup, an invalid value fails the revision (`ValidateOnStart`), like other options. The previous revision keeps serving.
  - On refresh, the helper binds and validates the new section. A valid value replaces the current one. An invalid value is rejected: the app keeps the last valid value, logs a warning that names the key and the validation errors, and increments `starter.runtime_settings.rejected` (dimension: options type). Each edit is applied or rejected once: the helper processes the section only when its own key-values changed, because one reload raises several change notifications.
  - Alert #10 ("Runtime setting rejected": counter > 0, Sev3 in prod and dev) links to the runbook. The fix is to correct the value in the store. Until then the app keeps working on the old value.
- Code reads `IRuntimeOptions<T>.CurrentValue` (our interface, the same shape as `IOptionsMonitor<T>`), reading it once per operation. Reading `IOptions<T>`, `IOptionsMonitor<T>` or `IOptionsSnapshot<T>` of a runtime options class would bypass the fallback.

**Visibility and audit**
- App Configuration resource logs (`Audit` category, to verify) go to the environment's Log Analytics workspace, so a change shows who made it and when.
- `docs/runbooks.md` lists every runtime setting: key, owner, allowed values and what changing it does.

**The sample** (approved 2026-12-04): Orders' `OrdersRuntimeOptions.FreeDeliveryThreshold` (`Runtime:Orders:FreeDeliveryThreshold`, a decimal from 0 to 1000000, code default 500, 100 in `appsettings.Development.json`). `POST /v1/orders` reads it once and stores `FreeDelivery = Total >= threshold` on the order, so a later change never rewrites placed orders; `OrderPlacedV1` doesn't carry it. Integration tests cover below, at and above the threshold, an edit applied without a restart, and invalid and unreadable edits keeping the last valid value.

**Local and tests:** values come from the host's `appsettings.Development.json` or test configuration under the same `Runtime:` section, and tests can change them at runtime through the configuration to exercise `IRuntimeOptions<T>` and its fallback.

**Rules (tests and analyzers)**
- Architecture test: every `*RuntimeOptions` class is registered through `AddRuntimeOptions<T>`, and no constructor or endpoint parameter takes `IOptions<T>`, `IOptionsMonitor<T>` or `IOptionsSnapshot<T>` of one.
- Unit test: an invalid refreshed value is rejected, the previous value stays, and the warning and counter are emitted.
- Architecture test: `Runtime:` keys appear only in `appsettings.Development.json` and `appsettings.Testing.json`, never in `appsettings.Dev/Prod.json` or the AppHost's shared settings. In Azure the store is their only source.

**Gap we fill:** `AddRuntimeOptions<T>` / `IRuntimeOptions<T>`, which keep the last valid value on refresh. The options library validates on access and has no keep-last-good behaviour. Binding, validators and App Configuration refresh remain the library's.

**Personal data:** prefer team mailboxes and distribution lists to personal addresses. Runtime values that hold personal data are redacted in logs like other classified data.

## External services (phase 7i)

AppHost owns `ExternalServices:<name>:Url` in its appsettings file. It is an HTTPS origin for Aspire discovery. Business settings continue to follow the host/shared split. API, Worker and job references are independent. The public service name and origin contain no credentials.

## Secrets (when needed)
- For `RequiresSecrets`, only the consuming resources receive the vault reference and Secrets User role. The configuration provider reads at startup. A revision restart is required on rotation. Vault-wide permission covers all secrets, so use separate vaults for isolation.
- Development permits a dedicated unencrypted user-secrets store on ServiceDefaults for local provider keys. This keeps them separate from the API's token signing material. Tests use synthetic settings and disable this source.
- None in the template — Azure dependencies use managed identity; Entra apps have no client secrets.
- When a third-party secret appears: Key Vault, loaded with Aspire's `AddAzureKeyVaultSecrets`, bound to options. Never in `appsettings*.json` (the AppHost's shared settings included), App Configuration plain values, or GitHub secrets for runtime use.

## Local emulator
- The App Configuration emulator is available via Aspire's `RunAsEmulator()` for anyone who wants to exercise the provider locally; not on by default (flags come from `appsettings.Development.json`, shared settings from the AppHost).

## Tests
- Integration/system tests set flags through test configuration (`feature_management:feature_flags`), and run with a flag on and off where it matters.
- A test asserts that an undefined flag evaluates to off.
- Architecture tests: options validated on start; flag constants have `Owner` + `RemoveBy` and none are past due; no `IsDevelopment()` outside Hosts (analyzer); no key in both the AppHost's shared settings and a host's `appsettings*.json`; overlays named after an app environment.
- Startup test per host: the app starts with `appsettings.Dev.json` plus the Dev shared settings, and with `appsettings.Prod.json` plus the Prod shared settings, plus fake wiring values.
- Unit tests (`Starter.BuildingBlocks.Tests`): `SharedSettings.For` applies the overlay over the base, flattens like configuration, ignores other environments' overlays, and its keys round-trip through environment variables.
