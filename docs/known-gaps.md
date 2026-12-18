# Known gaps

What the template doesn't yet cover or hasn't yet verified, and candidate improvements that were considered but not made. Each item says what would close it. When an item is closed, remove it here and record any lasting decision in an [ADR](adr/README.md).

## Not yet verified

| Gap | What would close it |
|---|---|
| The Grafana dashboard's rendering in the portal. The resource deploys and all 15 panel queries return data, but nobody has looked at the panels ([ADR 0024](adr/0024-deploy-grafana-dashboards-as-bicep.md)). | Open the deployed dashboard in a dev environment and check every panel renders with the `${ds}` data-source variable. |
| Action-group delivery. Alerts fire, but no email or webhook recipient has been configured in a test environment. | Set `Parameters__alert_emails` or `Parameters__alert_webhook` in a dev deploy and trigger an alert. |
| An interactive Scalar sign-in against live Entra. The authorization-code flow with PKCE was verified against intercepted requests, and Entra scopes and roles were verified with real tokens ([ADR 0018](adr/0018-generate-versioned-openapi-with-aspnet-core.md)). | Sign in through Scalar in a dev environment and call a protected endpoint. |
| Whether Dependabot updates the per-project `packages.lock.json` files, the per-script lock files and `.config/dotnet-tools.json`. No update has appeared to check. | Watch the first Dependabot NuGet PR in a generated repository. If it leaves lock files stale, add a workflow that restores and commits them. |
| A list of dev IP allow rules. One rule per entry is implemented, but only a single CIDR was tested in Azure ([ADR 0011](adr/0011-declare-the-network-in-the-apphost.md)). | Deploy dev with two or more entries in `Parameters__dev_allowed_ips`. |
| Three of the eight switch combinations: `--sample-module false` with `--ci github` and `--workflows false`, `--sample-module false` with `--ci none` and workflows on, and `--workflows false` with `--ci none` and the sample module. Verification covers the defaults, each switch off on its own and all switches off. | Add the three cases to `eng/verify-template.cs` and the template CI matrix, or show the switches can't interact. |
| A deploy with the Cloud Adoption Framework names. `aspire publish` produced valid names for dev, prod and a long solution name, but no environment has been deployed with them, and PSRule hasn't run on them ([ADR 0030](adr/0030-name-azure-resources-with-caf-abbreviations.md)). | Deploy dev, run PSRule on the published output and tear down. |
| Load testing and regional failover. | Out of scope so far. Azure Load Testing is the candidate. |

## Test gaps

- Idempotency "same key, still in progress → 409 with `Retry-After: 1`" and "handler returns 5xx → record deleted" have no test. Both need a way to hold or fail a request mid-flight.
- A real `DbUpdateConcurrencyException` rollback isn't reached through the API, because handlers compare the ETag before saving, so a stale request returns 412 earlier.
- `If-Match: *` and weak ETags are treated as non-matching (412). The [API pipeline](reference/api.md) doesn't say what they should do.
- No emulator test covers an ordered (session) subscription, because the sample topology declares none.
- `AzureNames` in the AppHost has no unit tests. Its rules run on every `aspire publish`, which fails on an invalid or duplicate name, but long app names, the shortening rules and `--azure-short-name` were only checked by hand; `eng/verify-template.cs` has no case that sets it. No test project builds the AppHost without starting it.

## Open questions

- **Azure Resource Management Private Link for App Configuration.** It might let dev's store be private-only, like prod's, and still be managed through ARM and the portal. That would remove dev/prod difference #3 ([Environments](concepts/azure.md)). It has not been tried.
- **A bounded inbox.** The inbox grows by one small row per handled message. The known way out is in [ADR 0028](adr/0028-build-messaging-on-the-service-bus-sdk.md).
- **An upgrade script.** [Upgrade a generated solution](guides/upgrade.md) documents a manual regenerate-and-diff recipe, and `.boring.json` and `.boring-module.json` record what a script would need. The script itself isn't written.
- **Pre-authorizing a client registered in the same deployment** (an `entra.bicep` output). This waits for built-in support for a second identity model.
- **The Azure Monitor exporter fix.** When a stable exporter fixes [Azure/azure-sdk-for-net#65038](https://github.com/Azure/azure-sdk-for-net/issues/65038), recheck it. Keep `EnableTraceBasedLogsSampler = false` either way ([ADR 0021](adr/0021-entra-only-telemetry-ingestion-with-unsampled-logs.md)).
- **The package-currency exception.** Packages and tools currently track their latest release instead of waiting two weeks. Review this before the first release ([ADR 0005](adr/0005-enforce-template-decisions-through-build-and-ci.md)).
- **Asp.Versioning.OpenApi.** Revisit it once a release targets the OpenAPI.NET 3.x object model ([ADR 0018](adr/0018-generate-versioned-openapi-with-aspnet-core.md)).

## Simplification candidates

These were reviewed on 2026-12-12 and are worth doing alongside related work. Each changes code that generated projects may depend on, so each needs a `CHANGELOG.md` entry.

| Area | Smaller implementation | Preserve |
|---|---|---|
| Job registration | Register the smoke job's HTTP client as a keyed client (`AddAsKeyed`), and register every job with `AddScoped<IJob, TJob>()`. | The client name and resilience settings. Removing the public factory parameter affects custom jobs in generated projects. |
| Teardown | Purge soft-deleted Key Vaults with `Azure.ResourceManager.KeyVault` (`GetDeletedKeyVaultAsync`, `PurgeDeletedAsync`) instead of REST calls. | The lookup-only 404 handling, the protection check, the scheduled date and cancellation. |
| SQL maintenance | Put the outbox and idempotency cleanup loops together in Platform and reuse `ModuleTables`. | Explicit predicates and retention periods, especially the exclusion of unsent outbox rows. No reverse dependency from Messaging to Platform. |
| Concurrency | Decode `If-Match` once, combining the comparison with setting the original value. | 428 for a missing header, 412 before domain logic, and EF's concurrency check for races after loading. |
| Runtime options | Replace the six-method activator with `AddActivatedSingleton`. | Activation before every hosted service starts, if that matters, plus last-valid-value handling and rejection metrics. |
| Generated CI | Factor the repeated restore and build into a local composite action. | Job names, the initial build gate, test isolation, coverage summaries and the contract baseline. |
| Test fixtures | `SqlServerFixture` and `AppFixture` ignore the retry helper's attempt number; take a `Func<Task<T>>`. The smoke system test can use `RunJobAsync` like its neighbours. | Startup diagnostics on failure. |
