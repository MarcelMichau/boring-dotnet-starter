# Configuration sources

Use this order to diagnose an unexpected value. See [configuration ownership](../concepts/configuration.md) before adding a new key.

## Environment names

| Where | `ASPNETCORE_ENVIRONMENT` / `DOTNET_ENVIRONMENT` | Settings file |
| --- | --- | --- |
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

- **A key is either a host setting or a shared setting, never both.** An architecture test (rule 22) fails when a key appears in the AppHost's `SharedSettings` (base or any overlay) and in any host's `appsettings*.json`. Environment variables override the files silently, so a key in both places would hide the file's value.
- **An overlay is named after an app environment.** An architecture test fails on any other name, which would never apply.

## Options pattern (host and shared settings)

- Each module owns an options class bound to its section: `OrdersOptions` ← `Orders`. Binding is the same whether the section comes from a host's files or from the shared settings.
- Data annotations + the **source-generated validator** (`[OptionsValidator]`) + `AddOptionsWithValidateOnStart<TOptions, TValidator>()`. A bad value fails startup → the new revision never becomes healthy → the previous one keeps serving.
- Code takes `IOptions<T>`; settings are fixed per revision.
- Architecture test (rule 15): every `*Options` class has a validator registered for startup validation.

## External services

A module declares each third-party HTTP service it calls in `IModule.ExternalServices` (see [Solution layout](../concepts/modules.md#hosts)). Its address is wiring, not a module setting:

- The AppHost's `appsettings.json` holds `ExternalServices:<name>:Url`, an HTTPS origin with no credentials, and the AppHost passes it to the API, the Worker and the jobs that declare the service, through Aspire service discovery. An architecture test (rule 23) checks every declared service has a valid origin.
- The module's other settings for that service (timeouts, retry counts) follow the [host and shared settings split](../concepts/configuration.md). Bind them to a small validated options class of the module's own; binding the experimental `HttpStandardResilienceOptions` type directly fails the build (`EXTEXP0001`).

The generated `docs/external-services.md` covers the client, outage handling, local development and test doubles.

## Secrets (when needed)

- None in the template: Azure dependencies use managed identity, and Entra apps have no client secrets.
- When a third-party secret appears: Key Vault, loaded with Aspire's `AddAzureKeyVaultSecrets`, bound to options. Never in `appsettings*.json` (the AppHost's shared settings included), App Configuration plain values, or GitHub secrets for runtime use.
- An external service declared with `RequiresSecrets` gives only the resources that call it the vault reference and the Key Vault Secrets User role. The configuration provider reads secrets at startup, so a rotation needs a revision restart. The role covers every secret in the vault; use separate vaults to isolate them.
- In `Development`, provider keys may live in a dedicated user-secrets store on ServiceDefaults, separate from the API's token signing key. Tests use synthetic settings and disable this source.

## Local emulator

- The App Configuration emulator is available via Aspire's `RunAsEmulator()` for anyone who wants to exercise the provider locally; not on by default (flags come from `appsettings.Development.json`, shared settings from the AppHost).

## Tests

- Integration/system tests set flags through test configuration (`feature_management:feature_flags`), and run with a flag on and off where it matters.
- A test asserts that an undefined flag evaluates to off.
- Architecture tests (rules 15, 16 and 22): options validated on start; flag constants have `Owner` + `RemoveBy` and none are past due; no key in both the AppHost's shared settings and a host's `appsettings*.json`; overlays named after an app environment. The analyzer bans `IsDevelopment()` outside Hosts.
- Startup test per host: the app starts with `appsettings.Dev.json` plus the Dev shared settings, and with `appsettings.Prod.json` plus the Prod shared settings, plus fake wiring values.
- Unit tests (`Starter.BuildingBlocks.Tests`): `SharedSettings.For` applies the overlay over the base, flattens like configuration, ignores other environments' overlays, and its keys round-trip through environment variables.
