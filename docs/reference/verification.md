# Contracts and CI

These checks cover API and event contracts, startup, infrastructure and the deployed application. See [test projects](tests.md) for the tests that run against local dependencies.

## Layer 5 — Contract tests (`Starter.ContractTests`)

- **OpenAPI drift**: the document the API serves must match the committed `openapi/v1.json`, apart from `servers`, which comes from the request. A local build [rewrites the file](api.md#openapi--scalar); with `CI=true` it doesn't, so the test fails on an uncommitted change.
- **Integration-event schemas**: for every `.Contracts` event type, generate a JSON Schema with `System.Text.Json`'s `JsonSchemaExporter` and compare with the committed `contracts/<subject>.schema.json`.
  - Any difference fails until the snapshot is updated in the PR (visible in review).
  - A compatibility checker fails outright on breaking changes to an existing version: removed properties, changed types, newly required properties. Breaking changes must go into a new `V2` type.
  - Schemas come from each module's source-generated JSON metadata, so they describe what goes on the wire.
  - CI compares with the base branch's snapshots (`CONTRACTS_BASELINE`), so an updated snapshot can't hide a breaking change.

## Layer 6 — Startup & database tests

- Each host (API, Worker, MigrationService) starts with `appsettings.Dev.json` + the Dev shared settings and with `appsettings.Prod.json` + the Prod shared settings (from the AppHost's `appsettings.json`), plus fake wiring values → invalid per-environment settings fail options validation in CI, not during a deploy.
- Database permission tests: app identities can't update/delete audit rows; the retention job deletes only expired rows; the erase job only pseudonymises actor columns.

## Layer 7 — Infrastructure checks (PSRule for Azure)

- CI runs `aspire publish --environment dev` and `--environment prod` to an artifacts folder, then `.ps-rule/analyse.ps1` with the `PSRule` and `PSRule.Rules.Azure` modules ([ADR 0023](../adr/0023-check-infrastructure-with-psrule.md)). The script compiles `main.bicep` and each compute module it doesn't reference to ARM JSON, generates placeholder values for parameters without defaults, and expands them in a resource group named `psrule-<env>`. The `microsoft/ps-rule` action's `.bicepparam` expansion lost most of `main.bicep`'s resources.
- Gap filled ([ADR 0023](../adr/0023-check-infrastructure-with-psrule.md)): Aspire emits NSG rules as child `securityRules` resources, while PSRule's NSG rules read only the inline `properties.securityRules`. The script copies the child rules across before analysis.
- **Baseline**: `Azure.Default` (Well-Architected-aligned, all pillars); `Azure.Pillar.Security` is a stricter option later.
- **Blocking**: any failed rule fails the PR, for both dev and prod output.
- **Suppressions** are `SuppressionGroup`s in `.ps-rule/`, each with its justification as the synopsis and scoped to the environments it applies to through the `psrule-<env>` resource group in each resource ID (`ps-rule.yaml` can only suppress by target name, and the globally unique names carry a resource-group suffix). Expected examples: dev Service Bus and dev App Configuration public network access (documented dev/prod differences), dev zone redundancy off, dev SQL serverless. Adding a suppression is a reviewed change like any other.
- Results uploaded as SARIF to GitHub code scanning (needs a public repository or GitHub Code Security; the upload doesn't fail the job, the PSRule steps are the gate).
- The Entra templates' Microsoft Graph resources drop out of expansion without errors ([ADR 0023](../adr/0023-check-infrastructure-with-psrule.md)), so they need no exclusion.
- PSRule was kept after review ([ADR 0023](../adr/0023-check-infrastructure-with-psrule.md)): every finding was fixed in the AppHost or is a documented, justified exception.

## Layer 8 — Deployed checks

- **After each deploy and every 5 minutes**: the in-environment smoke-test job (health + 401-without-token).
- **Later**: Azure Load Testing against dev.

## Tooling

- **MSTest 4 on Microsoft.Testing.Platform**, via the `MSTest.Sdk` project SDK; `dotnet test` runs in Microsoft.Testing.Platform mode (configured in `global.json`).
- MSTest built-in `Assert` / `CollectionAssert` / `StringAssert` only.
- Code coverage: `Microsoft.Testing.Extensions.CodeCoverage`, Cobertura reports summarised by ReportGenerator in each CI job's summary. Reported, not gated. Each CI job picks its test projects with `dotnet test --test-modules`, whose patterns match the built assemblies.
- `Microsoft.Extensions.TimeProvider.Testing` (`FakeTimeProvider`), `Microsoft.Extensions.Diagnostics.Testing` (`FakeLogger`); hand-written fakes for anything else, kept in `Starter.Testing` or the module's test project.
- Test data builders per module (`OrderBuilder`).
- Parallelism: class-level in integration tests (`MSTestParallelizeScope`); system tests serial (`[assembly: DoNotParallelize]`); unit, architecture and contract tests use MSTest's default (no parallelization within an assembly). `dotnet test` still runs test assemblies in parallel.
- Naming: `Method_Scenario_Expected`.

## NuGet package auditing

NuGet audits direct and transitive dependencies during restore for solution projects and file-based scripts. Restore fails on low (`NU1901`), moderate (`NU1902`), high (`NU1903`) and critical (`NU1904`) advisories. This applies locally, including to builds that restore implicitly, and in CI during locked restore. [Microsoft Learn](https://learn.microsoft.com/en-us/nuget/concepts/auditing-packages)

Run `dotnet restore --force` from the solution root to recheck the solution when an earlier restore is already up to date. Use `dotnet nuget why Acme.Shop.slnx <PackageId>` to trace a transitive dependency to the package that brings it in. Update the affected direct dependency or its closest parent, restore again and commit the updated lock files.

## CI (`ci.yml`, pull requests and pushes to `main`)

```text
build ─┬─ fast:        unit + architecture + contract + startup tests, build scripts   (no Docker)
       ├─ integration: module integration + database tests                            (Docker)
       ├─ system:      system tests                                                   (Docker)
       └─ infra:       aspire publish dev + prod → PSRule for Azure (SARIF)
```

All four jobs must pass to merge. Jobs run in parallel after the build.

- **CodeQL** (`--ci github` only): a `codeql.yml` workflow analyses C# (`github/codeql-action`, default query suite) on pull requests, on pushes to `main` and weekly. Results go to code scanning next to PSRule's SARIF. Code scanning alerts are reviewed in the PR; the workflow isn't one of the four merge-blocking jobs until the team has seen how noisy it is.
