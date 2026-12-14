# Configuration

Choose a setting’s owner and how quickly changes must take effect. Then use the corresponding [configuration source](../reference/configuration.md), [feature flag](../reference/feature-flags.md) or [runtime setting](../reference/runtime-settings.md).

```mermaid Hosts read their own files, shared values from the AppHost and operator settings from App Configuration in Azure.
flowchart TD
    A[Host settings] --> D[API or Worker]
    B[AppHost shared settings] --> D
    C[Azure App Configuration] --> D
```

## Key decisions

- **Code-owned settings start in the repo** and are reviewed in PRs. **Host settings**, read by one host, live in that host's `appsettings.json` + `appsettings.{Environment}.json`. **Shared settings**, read by more than one host, live once in the AppHost's `appsettings.json` under `SharedSettings`, with an overlay per app environment.
- **App Configuration holds only people-owned values**: feature flags and runtime settings. Deployments never write it.
- **Shared settings reach the apps as environment variables from the AppHost**, locally and in Azure. They are part of each revision, so a settings-only change gives every app a new revision, and a rollback restores the revision's own values for as long as the revision exists.
- **Runtime settings are the exception: people own them, and they live only in App Configuration.** They hold values an operator changes without a deploy, are few, sit under the `Runtime:` prefix, refresh like flags, are never written by deployments, and keep their last valid value when an edit fails validation.
- **Where a setting goes** follows the decision order in "Where does a setting go?" below.
- **Flag access**: dev's App Configuration store has public network access enabled with Entra-only auth (access keys disabled), so flags can be toggled from a laptop. Prod's store stays private; flags are toggled from a network connected to the prod VNet. → documented dev/prod difference.
- **Open question**: Azure Resource Management Private Link might let both stores stay private and still be managed through ARM and the portal. It hasn't been tried. If it works cleanly, dev can return to private-only.
- **Stale flags fail the build** once their `RemoveBy` date has passed.
- **Environment names**: apps run as `Dev` / `Prod` in Azure (`Development` locally, `Testing` in tests), so `appsettings.{Environment}.json` layering works natively.
- **Use Microsoft.FeatureManagement's documented capabilities wherever they exist** ([reference](https://learn.microsoft.com/en-us/azure/azure-app-configuration/feature-management-dotnet-reference)); custom code only where the library has no equivalent (listed under "Gaps we fill").

## Where does a setting go?

Three questions place a setting: **who knows the value**, **who changes it**, and **how fast a change must take effect**. Whether the value differs between environments doesn't decide anything. Every location already handles that: per-environment files, per-profile AppHost wiring, and one App Configuration store per environment.

Take the first answer that applies:

1. **Is it a secret?** → **Key Vault**. Never repository files, environment variables or App Configuration values. Development-only provider keys may use the dedicated user-secrets store below.
2. **Is the value only known once the infrastructure exists** (endpoints, connection info, client IDs, managed identity IDs)? → **Wiring**: environment variables injected by the AppHost. Nobody types these values; the AppHost passes along what provisioning produced.
3. **Must someone outside the code change it, effective without a deploy?** → **App Configuration, people-owned.** Use a **feature flag** for on/off, rollout or targeting. Use a **runtime setting** for a value an operator tunes, such as notification recipients or a throttle during an incident (see "Runtime settings"). If business users should manage it through the product, it's **module data** (an admin endpoint, audited), not configuration.
4. **Otherwise the code owns it and it changes through a PR.** If one host reads it → **host setting** in that host's `appsettings.json` + `appsettings.{Environment}.json`. If more than one host reads it → **shared setting** in the AppHost's `SharedSettings` section, which the AppHost forwards to every app and job.

| Kind | Examples | Where it lives | Changed by | Takes effect |
| --- | --- | --- | --- | --- |
| **Secrets** | None today | Key Vault, when the first one appears | Out of band | New revision |
| **Wiring** | Connection info, `AzureAd:ClientId`, App Configuration endpoint, managed identity client IDs | Environment variables injected by the AppHost | Deploy (infrastructure output) | New revision |
| **Feature flags** | `Orders.ExpressCheckout` | Azure App Configuration (Azure); `feature_management` section in config (local/tests) | People, at runtime | ~30s, no restart |
| **Runtime settings** | `Runtime:Orders:FreeDeliveryThreshold` (the sample) | Azure App Configuration, `Runtime:` prefix (Azure); host `appsettings.Development.json` / test config (local/tests) | People, at runtime | ~30s, no restart, `IRuntimeOptions<T>` (keeps last valid value) |
| **Shared settings** | Module options read by the API and the Worker (`Orders:ExpireUnpaidAfter`), `AzureMonitor:SamplingRatio` | The AppHost's `appsettings.json`: `SharedSettings` + `SharedSettings:Environments:<Environment>`, set as environment variables on every app and job; tests load the same file | PR + deploy | New revision |
| **Host settings** | Rate limits, timeouts, `Api:Docs:Enabled`, `Audit:RetentionDays` (Worker) | The host's `appsettings.json` + `appsettings.{Environment}.json` in the repo | PR + deploy | New revision |

### Common mix-ups

- **Hand-written values as environment variables.** The value ends up spread across AppHost code, outside the options files reviewers look at, and skips the per-environment layering and startup tests that cover the files. Environment variables carry only what provisioning produces, plus the shared settings the AppHost forwards from its reviewed `appsettings.json`.
- **Code-owned settings in App Configuration** "because they differ by environment". The files already do that, and a value edited in the portal drifts away from the repo.
- **Operator-owned values in files.** Changing a team mailbox shouldn't need a release.

## Shared settings: how they reach the apps

**Where they live.** The AppHost's `appsettings.json`. The template ships only the Dev sampling overlay; the `Orders` base value below shows where a module's shared default would go (`OrdersOptions.ExpireUnpaidAfter` defaults to one day in code):

```jsonc
"SharedSettings": {
  "Orders": { "ExpireUnpaidAfter": "1.00:00:00" },          // base: every environment (illustrative)
  "Environments": {
    "Dev": { "AzureMonitor": { "SamplingRatio": 1.0 } }     // overlay: app environment Dev only (shipped)
  }
}
```

Overlays are named after the app environment (`Development`, `Testing`, `Dev`, `Prod`), the same names as the hosts' `appsettings.{Environment}.json`. They aren't the AppHost's own `appsettings.{Environment}.json` because the AppHost's environment name under `aspire deploy --environment dev` doesn't reliably match the files' casing, and tests run as `Testing`, which has no AppHost profile.

### Flow

1. `SharedSettings.For(configuration, environment)` in `Starter.ServiceDefaults` takes the base values, applies the environment's overlay, and flattens the result like configuration keys (`Section:Key`, arrays as `Section:0`).
2. The AppHost calls it with `profile.AppEnvironment` and sets each key as an environment variable (`Orders__ExpireUnpaidAfter`) on the API, the Worker, the MigrationService and every job (`Compute.WithSharedSettings`), locally and in Azure.
3. `Starter.Testing` links the AppHost's `appsettings.json` into the test output. `ApiFactory` loads the shared settings for `Testing`, and the architecture tests' `TestHosts` helper loads the shared settings for the environment under test. The Dev and Prod startup tests therefore validate exactly what Azure gets. System tests run the real AppHost, which forwards them itself.

**What this gives up:** a host started without the AppHost (`dotnet run` on the API alone, or its image by hand) has no shared settings, and `ValidateOnStart` names the missing ones. The values are visible on each container app in the portal, which is fine: secrets never go here.

## Related decisions

- [ADR 0002: Bind configuration at the host boundary](../adr/0002-bind-configuration-at-the-host-boundary.md)
