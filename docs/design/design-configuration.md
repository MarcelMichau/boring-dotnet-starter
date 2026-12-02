# Configuration & feature flags — v2, settled (2026-12-02)

Scope: where settings, secrets and feature flags live in each environment, how they're validated, how they change, and how code uses them.

## Settled decisions
- **Static settings live in repo files** (`appsettings.json` + `appsettings.{Environment}.json`), not in App Configuration.
- **App Configuration holds feature flags only**, toggled at runtime, never written by deployments.
- **Flag access**: dev's App Configuration store has public network access enabled with Entra-only auth (access keys disabled), so flags can be toggled from a laptop. Prod's store stays private; flags are toggled from a network connected to the prod VNet. → documented dev/prod difference.
- **Spike S19**: Azure Resource Management Private Link, to test whether both stores could stay private and still be managed through ARM/portal. If it works cleanly, dev can return to private-only.
- **Stale flags fail the build** once their `RemoveBy` date has passed.
- **Environment names**: apps run as `Dev` / `Prod` in Azure (`Development` locally, `Testing` in tests), so `appsettings.{Environment}.json` layering works natively.
- **Use Microsoft.FeatureManagement's documented capabilities wherever they exist** (reference: https://learn.microsoft.com/en-us/azure/azure-app-configuration/feature-management-dotnet-reference); custom code only where the library has no equivalent (listed under "Gaps we fill").

## Why static settings stay out of App Configuration
App Configuration has public network access disabled (prod) / is private-endpoint-first (dev). Writing key-values from a deployment (Bicep `keyValues`) to a private store goes through ARM's data-plane proxy, which requires pass-through auth, private-link delegation **and an Azure Resource Management Private Link** — an extra resource and moving part just to push settings. Repo files are reviewable, versioned with the code, and roll back with it.

## Kinds of configuration
| Kind | Examples | Where it lives | Changed by | Takes effect |
|---|---|---|---|---|
| **Static settings** | Rate limits, timeouts, `Api:Docs:Enabled`, module options (`Orders:ExpireUnpaidAfter`), `Audit:RetentionDays` | `appsettings.json` + `appsettings.{Environment}.json` in the repo | PR + deploy | New revision |
| **Wiring** | Connection info, `AzureAd:ClientId`, App Configuration endpoint, managed identity client IDs | Environment variables injected by the AppHost | Deploy | New revision |
| **Feature flags** | `Orders.ExpressCheckout` | Azure App Configuration (Azure); `feature_management` section in config (local/tests) | Runtime toggle | ~30s, no restart |
| **Secrets** | None today | Key Vault, when the first one appears | Out of band | New revision |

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
5. Azure App Configuration — **feature flags only** (`UseFeatureFlags()`, no plain key-values selected). Dev and prod only.

## Options pattern (static settings)
- Each module owns an options class bound to its section: `OrdersOptions` ← `Orders`.
- Data annotations + the **source-generated validator** (`[OptionsValidator]`) + `.ValidateOnStart()`. A bad value fails startup → the new revision never becomes healthy → the previous one keeps serving.
- Code takes `IOptions<T>`; settings are fixed per revision.
- Architecture test: every `*Options` class has a validator registered with `ValidateOnStart`.

## Feature flags — built on Microsoft.FeatureManagement
**Packages**: `Microsoft.FeatureManagement` (all hosts), `Microsoft.FeatureManagement.AspNetCore` (API), App Configuration provider via Aspire's `Aspire.Microsoft.Extensions.Configuration.AzureAppConfiguration` (managed identity), `Microsoft.Azure.AppConfiguration.AspNetCore` for the refresh middleware.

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
- Flags refresh on the default 30-second interval.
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
4. Worker refresh loop — background refresh trigger.

## Secrets (when needed)
- None in the template — Azure dependencies use managed identity; Entra apps have no client secrets.
- When a third-party secret appears: Key Vault, loaded with Aspire's `AddAzureKeyVaultSecrets`, bound to options. Never in `appsettings*.json`, App Configuration plain values, or GitHub secrets for runtime use.

## Local emulator
- The App Configuration emulator is available via Aspire's `RunAsEmulator()` for anyone who wants to exercise the provider locally; not on by default (flags come from `appsettings.Development.json`).

## Tests
- Integration/system tests set flags through test configuration (`feature_management:feature_flags`), and run with a flag on and off where it matters.
- A test asserts that an undefined flag evaluates to off.
- Architecture tests: options validated on start; flag constants have `Owner` + `RemoveBy` and none are past due; no `IsDevelopment()` outside Hosts (analyzer).
- Startup test per host: the app starts with `appsettings.Dev.json` and `appsettings.Prod.json` + fake wiring values.
