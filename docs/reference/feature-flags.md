# Feature flags

The Orders sample uses `Orders.ExpressCheckout`. Check the flag definition, targeting and refresh interval when behaviour differs between callers.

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

### Evaluating flags

- Inject **`IVariantFeatureManagerSnapshot`** in request-scoped code (endpoints, handlers): it caches each flag's state for the request, so a flag can't flip halfway through one request. Background code uses `IVariantFeatureManager`.
- `IsEnabledAsync(OrdersFeatures.ExpressCheckout)` for on/off; `GetVariantAsync(...)` when a flag has variants.
- Built-in filters available to flags without code: `Microsoft.Targeting`, `Microsoft.Percentage`, `Microsoft.TimeWindow` (incl. recurrence), with `requirement_type` `Any` / `All`.
- Swapping implementations per variant: `.WithVariantService<T>(flag)` + `[VariantServiceAlias("…")]`, resolved through `IVariantServiceProvider<T>`.

**Targeting** (`Microsoft.Targeting`: users, groups, rollout percentages, exclusions)

- The library's default ASP.NET Core accessor (`DefaultHttpTargetingContextAccessor`) uses `Identity.Name` and role claims, which for Entra tokens would target on display names. So we register the library's extension point with our own accessor:
  - `UserId` = `oid` claim (stable object ID; works for users and service callers).
  - `Groups` = `groups` claim (Entra security groups) + `roles` claim (app roles, so a flag can target a calling service).
- Worker code that knows who initiated a message passes a `TargetingContext` explicitly (contextual evaluation); otherwise flags are evaluated without user context (on/off, percentage, time window).

### Telemetry

- Per-flag `"telemetry": { "enabled": true }` makes the library emit a `FeatureFlag` event on the current `Activity` via the `Microsoft.FeatureManagement` `ActivitySource`.
- ServiceDefaults adds that source to OpenTelemetry tracing (`.AddSource("Microsoft.FeatureManagement")`), so evaluations appear on the request's trace in Application Insights through the Azure Monitor distro. (The separate `Microsoft.FeatureManagement.Telemetry.ApplicationInsights` package targets the classic Application Insights SDK, which the template doesn't use.)

### Refresh

- Flags refresh on the default 30-second interval. Shared settings don't refresh: they arrive with a new revision.
- API: `app.UseAzureAppConfiguration()` (request-driven refresh).
- Worker: a small `BackgroundService` calls `IConfigurationRefresher.TryRefreshAsync()` on the same interval, since no requests trigger refresh there.

### Endpoints

- Gating a whole endpoint on a flag: the library's `[FeatureGate]` / `IDisabledFeaturesHandler` cover MVC and Razor Pages, but no minimal API gate is documented. We add one small endpoint filter, `.RequireFeature(flag)`, that evaluates via `IVariantFeatureManagerSnapshot` and returns 404 when off — same behaviour as the library's default disabled handler.

### Lifecycle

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
- **Architecture test (rule 16) fails the build** when a flag's `RemoveBy` date has passed, or when a flag constant lacks `Owner` / `RemoveBy`.
- Removal order: delete the code path → deploy → delete the flag from App Configuration.

### Gaps we fill (library has no equivalent)

1. `EntraTargetingContextAccessor` — claims mapping (via the library's `WithTargeting<T>()` extension point).
2. `.RequireFeature(flag)` — minimal API endpoint gate.
3. `[FeatureFlag(Owner, RemoveBy)]` + architecture test — lifecycle / stale-flag detection.
4. Worker refresh loop — background refresh trigger (also refreshes runtime settings).
5. `AddRuntimeOptions<T>` / `IRuntimeOptions<T>` — last-valid-value fallback for runtime settings (see "Runtime settings").
