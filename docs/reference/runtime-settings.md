# Runtime settings

Use these for operator-owned values such as the Orders free delivery threshold. A failed refresh preserves the last valid value.

## Runtime settings

**What they are.** Values that people outside the code own and change without a deploy, such as notification recipients or an operational throttle. Flags answer "is this on, and for whom?". Runtime settings answer "what value right now?". They are meant to be few. Most settings stay code-owned, in files.

**Not for:** secrets (Key Vault), values that must change together with a code release (host or shared settings), wiring, or data business users manage in the product (module data).

### Storage and ownership

- Unlabelled key-values under the `Runtime:` prefix in each environment's App Configuration store, for example `Runtime:Orders:FreeDeliveryThreshold`. The prefix marks them in the store and in code. The provider loads them with `Select("Runtime:*")`, next to `UseFeatureFlags()`.
- **Written by people, never by deployments**, like flags. The same people and the same access path: App Configuration Data Owner (dev: the team, from a laptop; prod: the ops group, from a network connected to the prod VNet). A deploy therefore can't overwrite an operator's change.
- A missing key means the code default: the options class's property initializer. The app must be correct with no runtime keys in the store at all, so a fresh environment works before anyone sets a value.
- A revision rollback doesn't roll back runtime settings. That is intended: they belong to the environment, not to a release.

### Refresh

- `ConfigureRefresh(refresh => refresh.RegisterAll())` on the `Runtime:*` selection with the same 30-second interval, driven by the existing triggers (API middleware, Worker refresh loop).

### Code

- Each runtime setting is an options class named `*RuntimeOptions`, registered with one helper, `AddRuntimeOptions<T, TValidator>(section, static (section, options) => section.Bind(options))`, and bound to its `Runtime:<Module>:…` section with the source-generated validator. The bind lambda sits at the call site, where the type is concrete, so the configuration binding generator replaces it with generated code (it can't bind a generic type inside the helper).
- **Validation keeps the last valid value.** The options library alone would throw `OptionsValidationException` every time an invalid value is read after a refresh. A portal typo would then fail requests with 500s and fail Worker messages until they dead-letter. Instead:
  - At startup, an invalid value fails the revision (`ValidateOnStart`), like other options. The previous revision keeps serving.
  - On refresh, the helper binds and validates the new section. A valid value replaces the current one. An invalid value is rejected: the app keeps the last valid value, logs a warning that names the key and the validation errors, and increments `starter.runtime_settings.rejected` (dimension: options type). Each edit is applied or rejected once: the helper processes the section only when its own key-values changed, because one reload raises several change notifications.
  - Alert #10 ("Runtime setting rejected": counter > 0, Sev3 in prod and dev) links to the runbook. The fix is to correct the value in the store. Until then the app keeps working on the old value.
- Code reads `IRuntimeOptions<T>.CurrentValue` (our interface, the same shape as `IOptionsMonitor<T>`), reading it once per operation. Reading `IOptions<T>`, `IOptionsMonitor<T>` or `IOptionsSnapshot<T>` of a runtime options class would bypass the fallback.

### Visibility and audit

- App Configuration resource logs (`Audit` category, to verify) go to the environment's Log Analytics workspace, so a change shows who made it and when.
- `docs/runbooks.md` lists every runtime setting: key, owner, allowed values and what changing it does.

**The sample**: Orders' `OrdersRuntimeOptions.FreeDeliveryThreshold` (`Runtime:Orders:FreeDeliveryThreshold`, a decimal from 0 to 1000000, code default 500, 100 in `appsettings.Development.json`). `POST /v1/orders` reads it once and stores `FreeDelivery = Total >= threshold` on the order, so a later change never rewrites placed orders; `OrderPlacedV1` doesn't carry it. Integration tests cover below, at and above the threshold, an edit applied without a restart, and invalid and unreadable edits keeping the last valid value.

**Local and tests:** values come from the host's `appsettings.Development.json` or test configuration under the same `Runtime:` section, and tests can change them at runtime through the configuration to exercise `IRuntimeOptions<T>` and its fallback.

### Rules (tests and analyzers)

- Architecture test (rule 22): every `*RuntimeOptions` class is registered through `AddRuntimeOptions<T>`, and no constructor or endpoint parameter takes `IOptions<T>`, `IOptionsMonitor<T>` or `IOptionsSnapshot<T>` of one.
- Unit test: an invalid refreshed value is rejected, the previous value stays, and the warning and counter are emitted.
- Architecture test (rule 22): `Runtime:` keys appear only in `appsettings.Development.json` and `appsettings.Testing.json`, never in `appsettings.Dev/Prod.json` or the AppHost's shared settings. In Azure the store is their only source.

**Gap we fill:** `AddRuntimeOptions<T>` / `IRuntimeOptions<T>`, which keep the last valid value on refresh. The options library validates on access and has no keep-last-good behaviour. Binding, validators and App Configuration refresh remain the library's.

**Personal data:** prefer team mailboxes and distribution lists to personal addresses. Runtime values that hold personal data are redacted in logs like other classified data.
