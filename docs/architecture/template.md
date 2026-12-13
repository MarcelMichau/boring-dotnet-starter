# Template packaging, switches and scripts

Scope: how the starter is installed and instantiated with `dotnet new`, which choices are switchable, how new modules are added, the one-time setup scripts, and how the template itself is tested.

## Key decisions
- **Module registration is explicit**: one line per module in `ModuleCatalog.All` (`src/Modules/Starter.Modules`), which every host and the AppHost loop over; `boring-module` prints that line, and an architecture test fails until every module is listed. No source generator.
- **Switches**: `--sample-module`, `--workflows`, `--ci` only.
- **The module template is generated into the repository** with the solution name already substituted.
- **One-time setup ships as scripts written as .NET file-based apps** (`dotnet scripts/<name>.cs`, reference: https://learn.microsoft.com/en-us/dotnet/core/sdk/file-based-apps), so they're cross-platform and need nothing beyond the .NET SDK the template already requires (plus `gh` for the GitHub steps).

## Principles
- **Architecture is not switchable.** Switches exist only for genuinely optional parts; each one doubles the combinations to test.
- **No deployment values at template time.** Subscription, region, resource group, allowed IPs etc. are deploy parameters (GitHub Environment variables).
- **Generated output builds and passes all tests immediately**, for every combination of switches.

## Packages and templates
| Template | Short name | Type | Purpose |
|---|---|---|---|
| Boring .NET Starter | `boring` | solution | Creates the whole repository |
| Boring module | `boring-module` | item (multi-project) | Adds a new module to an existing repository |

- `boring` is distributed in one NuGet template package (`Boring.Templates`, `PackageType=Template`). Until it's published to NuGet, install it from a clone or a packed `.nupkg` ([Getting started](../getting-started.md#install-the-template)); afterwards `dotnet new install Boring.Templates`.
- `boring-module` is generated into each repository (`templates/module/`), installed with `dotnet new install ./templates/module` (README step).
- How the outer template generates it ([ADR 0026](../adr/0026-add-modules-with-a-generated-item-template.md)): the inner config is committed in the `boring` template as `templates/module/_template.config/template.json.in`. The outer template's `sources[].rename` maps it to `.template.config/template.json`. A nested `.template.config` would be registered as a second, unsubstituted template in the NuGet package and dropped from the output; renaming only the folder isn't enough. The outer template substitutes `Starter` in the inner template, as in any other file. Conditionals meant for the inner template are wrapped in `//-:cnd:noEmit` … `//+:cnd:noEmit` (or the equivalent comment style for non-C# files) so the outer template leaves them alone.
- `sourceName` = `Starter`: `dotnet new boring -n Acme.Shop` renames every `Starter.*` project, namespace and file to `Acme.Shop.*`.

## Switches on `boring`
| Switch | Type | Default | Effect |
|---|---|---|---|
| `-n|--name` | string | folder name | Solution / root namespace (e.g. `Acme.Shop`) |
| `--sample-module` | bool | `true` | Include the Orders module (+ Contracts, tests, sample consumer, workflow, job, audit, flag). `false` → empty `src/Modules/`, ready for `boring-module` |
| `--workflows` | bool | `true` | Durable Task Scheduler resource, worker registration and sample orchestration. `false` removes them |
| `--ci` | choice: `github`, `none` | `github` | GitHub Actions workflows, PSRule config, code-scanning upload, GitHub steps in the bootstrap script |
| `--skip-restore` | bool | `false` | Standard: skip the restore post action |

## Adding a module: `boring-module`
```
dotnet new boring-module -n Billing [--with-example]
```
Creates:
```
src/Modules/Billing/
  Acme.Shop.Billing/               # BillingModule.cs, Domain/, Features/, IntegrationEvents/, Jobs/, Persistence/
  Acme.Shop.Billing.Contracts/     # BillingPermissions (incl. Billing.Audit.Read), BillingRoles (Billing.Auditor), IntegrationEvents/
tests/Modules/Billing/
  Acme.Shop.Billing.Tests/
  Acme.Shop.Billing.IntegrationTests/
```
Pre-wired: `billing` SQL schema with outbox, inbox and audit tables + initial migration (incl. audit permission grants); messaging description (topic `billing`, no subscriptions yet); permission and user role constants; audit read endpoint (audit permission plus the `Auditor` user role); options class with validator; empty `Features/`. `--with-example` adds one example feature end to end. The generated README covers EF 11 offline removal for an unapplied, unshipped example. The module Contracts project includes a topic name constant. The generated external-services guide covers the opt-in client and testing pattern.

**Module record** (upgrade readiness): each generated module carries `src/Modules/<Name>/.boring-module.json` with the package, template (`boring-module`), version, commit, name and `withExample`, so a later upgrade script can regenerate it. The outer package build stamps the version and commit into the module template (the same `StampTemplateProvenance` target as `.boring.json`); `withExample` replaces a quoted placeholder through a `switch`-generated symbol in the module template, so the module template's copy in a generated repository stays plain JSON (conditionals there read as comments to a linter and make the file invalid JSON). It lives beside the module, so it moves and is deleted with it.

**Shipped migrations are never edited.** Generated projects apply the module template's migrations, and a three-way merge of an edited migration applies cleanly to a project's already-applied copy and then fails at startup. A schema change to a building block (outbox, inbox, audit tables) is a new migration in the module template and the Orders sample, and `CHANGELOG.md` gets a migration recipe for projects whose modules already exist. The same holds for `PlatformDbContext`.

**Post actions** ([ADR 0026](../adr/0026-add-modules-with-a-generated-item-template.md)). Run from the repository root:
```
dotnet new boring-module -n Billing --allow-scripts yes
```
1. Add the four projects to `Acme.Shop.slnx` with a **run-script** post action: `dotnet sln Acme.Shop.slnx add --include-references false <the four projects>`. The built-in "add projects to solution" post action can't be used. `.slnx` detection works, but `dotnet sln add` defaults to `--include-references true`, and that fails (and saves nothing) whenever a referenced project, such as a building block, is already in a solution folder ([dotnet/sdk#53825](https://github.com/dotnet/sdk/issues/53825)). The post action can't pass the flag. Run-script post actions need `--allow-scripts yes`. Without it, `dotnet new` prompts, and with stdin closed (CI) it loops forever, so the README and template CI always pass it. `--allow-scripts no` skips the step and prints the exact command.
2. Reference the module from the **module catalog** project (`src/Modules/Starter.Modules`) with the built-in "add reference" post action: `targetFiles` = the catalog project, `reference` = the new module project with `applyFileRenamesToArgs: ["reference"]`. The processor first searches for a project file in the output folder and its parents, so the template must run from the repository root, where there is none. The catalog is the only project that references modules: the hosts and the AppHost reference the catalog (the AppHost with `IsAspireProjectResource="false"`), so no host project changes.
3. Restore.
4. **Print the catalog line** to add, via the "display manual instructions" post action with `applyFileRenamesToManualInstructions: true`, so the real module name appears. Post-action arguments and instructions aren't substituted without these flags. The line is `new Acme.Shop.Billing.BillingModule(),` in `ModuleCatalog.All` (fully qualified, so it needs no `using`), then `UPDATE_SNAPSHOTS=1` for the contract tests (the OpenAPI document gains the module's endpoints).

**Safety net**: architecture tests (rule 19 in [Testing](testing.md#layer-4--architecture-tests-starterarchitecturetests-archunitnet)). Every module project in the `.slnx` is referenced by the catalog project; every module assembly has exactly one public `IModule` class, listed exactly once in `ModuleCatalog.All`, with a unique name; and no host project references a module directly. The tests fail with a message naming the line or command to add. A module's `IModule` hooks for the API, the Worker and the MigrationService have no default, so a module can't forget one; jobs and workflows are optional.

## Scripts (.NET file-based apps)
```
scripts/
  Directory.Build.props      # isolates scripts from the solution's analyzer/test settings; keeps CPM
  bootstrap.cs               # one-time Azure + GitHub setup per environment
  teardown.cs                # removes what bootstrap created (after `aspire destroy`)
  dev-token.cs               # mints a local dev token with chosen module permissions, user roles and claims (wraps dotnet user-jwts)
  restore-tools.cs           # dotnet tool restore, retried once for dotnet/sdk#53783 (used by CI)
  test.cs                    # runs test projects with coverage the way CI does
  shared/                    # Repository.cs, Out.cs, Shell.cs and Tenant.cs are #:include files, excluded from script execution
```
- Run as `dotnet scripts/bootstrap.cs -- --environment dev …` on any OS; on Unix also `./scripts/bootstrap.cs` via shebang (`#!/usr/bin/env -S dotnet --`).
- Packages via `#:package` **without versions** — versions come from the repo's `Directory.Packages.props` (central package management), so scripts and app share one version set.
- `scripts/Directory.Build.props` keeps file-based apps from inheriting app-only settings — implicit build files in parent folders apply to every file-based app beneath them.
- `.gitattributes`: `scripts/**/*.cs text eol=lf`; `.editorconfig` `[scripts/**.cs]`: `end_of_line = lf`, `charset = utf-8`. Shebang execution requires LF and no BOM; a BOM breaks it outright, and some editors add one ([ADR 0027](../adr/0027-write-scripts-as-file-based-apps.md)).
- Lock files, one per script: `scripts/Directory.Build.props` sets `RestorePackagesWithLockFile` and `NuGetLockFilePath=$(MSBuildProjectName).packages.lock.json`, so each script commits its own `<name>.cs.packages.lock.json`. The default path, `scripts/packages.lock.json`, would be shared and overwritten by every script. CI restores in locked mode ([ADR 0027](../adr/0027-write-scripts-as-file-based-apps.md)).
- `scripts/Directory.Build.props` isolates only from the root `Directory.Build.props`. If the solution ever adds a root `Directory.Build.targets`, `scripts/` needs its own too.
- CI (fast job) builds every script (`dotnet build scripts/<name>.cs`) so they can't rot.
- Arguments parsed with `System.CommandLine`; every script supports `--what-if` (prints the plan, changes nothing) and is idempotent (safe to re-run).

### `bootstrap.cs` — what it does, per environment
Authenticated as the person running it (`DefaultAzureCredential`: Azure CLI, Visual Studio, etc.; GitHub via `gh auth`). The tenant is resolved from the target subscription and used for every Azure and Graph token. It comes from the challenge ARM returns to an unauthenticated request for the subscription, so no token from the wrong tenant is needed to find it. It is never taken from the CLI's default tenant, which can be a different directory ([ADR 0012](../adr/0012-deploy-as-a-managed-identity-with-oidc.md)).
1. Create resource group `rg-<app>-<env>` in the chosen location.
2. Create a **user-assigned managed identity** as the deploy identity (no app registration or secret needed) with a GitHub OIDC **federated credential**. Use the repository's effective environment subject, including the owner and repository IDs for immutable default claims. Read repository metadata and OIDC settings through `gh`: GitHub's repository OIDC settings report `sub_claim_prefix` for the default template, so the subject is that prefix plus `:environment:<env>`. Accept an exact subject override when the repository uses a custom template or its effective format cannot be determined reliably. Show the resolved subject in `--what-if`. [GitHub OIDC reference](https://docs.github.com/en/actions/reference/security/oidc#immutable-subject-claims)
3. Azure RBAC on that resource group only: **Contributor** + **Role Based Access Control Administrator** with a condition limiting it to assigning the specific roles the AppHost grants (instead of unconstrained User Access Administrator). The role list is derived from the AppHost: the script runs `aspire publish` for the environment and collects the role definition IDs from the generated role assignments. When the AppHost starts granting a new role, rerun the bootstrap to update the condition. The deploy workflow runs the same check before `aspire deploy`. If a published role is missing from the condition, it fails with a message naming the role and the bootstrap command ([ADR 0012](../adr/0012-deploy-as-a-managed-identity-with-oidc.md)).
4. Microsoft Graph: assign the `Application.ReadWrite.OwnedBy` app role to the deploy identity's service principal. Needs an admin; if the caller lacks rights, the script prints the exact admin step and continues.
5. GitHub (`--ci github`): create the Environment (`prod` with required reviewers from `--prod-reviewers`), set variables `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID` (for `azure/login`), `Azure__SubscriptionId`, `Azure__TenantId`, `Azure__Location`, `Azure__ResourceGroup`, and `Parameters__dev_allowed_ips` from `--dev-allowed-ips`. No secrets are needed. With `--ci none` the script prints the same variables and needs `--oidc-subject`.
6. Wait until the new Azure role assignments and the Graph app role are visible to the deploy identity, because Azure RBAC and Entra are eventually consistent (a first login about 30 s after assignment found no subscriptions; [ADR 0012](../adr/0012-deploy-as-a-managed-identity-with-oidc.md)). Poll with a timeout; on timeout, report that propagation is still pending rather than failing.
7. Print a summary and the next step (`git push` to trigger the first deploy).

The plan names each role from Azure's role definitions when the script is signed in, falling back to a built-in table of the roles the template grants (a `--what-if` run with no Azure sign-in uses only the table), so a role a project adds is shown by name rather than GUID.

Libraries: Azure.Identity, Azure.ResourceManager (+ Resources, ManagedServiceIdentities, Authorization), Microsoft.Graph, System.CommandLine — all Microsoft. GitHub steps shell out to `gh`.

### `teardown.cs` — what it removes, per environment
Run after `aspire destroy`. Deletes the environment's Entra app registrations by `uniqueName` (resource group deletion leaves them behind) and purges them from the directory recycle bin, so the names can be reused ([ADR 0013](../adr/0013-register-entra-applications-as-bicep.md)). Then deletes the container apps and jobs (a direct environment delete is refused with `ManagedEnvironmentHasContainerApps` while any remain, [ADR 0014](../adr/0014-run-migrations-as-a-job-before-rollout.md)), then deletes the Container Apps environment directly and waits until it is gone: during resource group deletion the environment sits in `ScheduledForDelete` and holds the VNet, and only a direct delete moves it on ([ADR 0010](../adr/0010-deploy-from-ci-without-cached-state.md), [ADR 0011](../adr/0011-declare-the-network-in-the-apphost.md), [ADR 0013](../adr/0013-register-entra-applications-as-bicep.md)). Finally removes the resource groups and the GitHub environment variables that bootstrap set.

## Generated repository extras
- `README.md`: prerequisites (.NET 11 SDK, an Aspire container runtime, the Azure CLI, `gh` for setup), `dotnet tool restore`, `dotnet scripts/dev-token.cs` and `dotnet aspire run`, tests, code quality, adding a module, endpoint conventions, settings, caching, bootstrapping and deploying to Azure, template provenance.
- **`NuGet.config` with package source mapping**: `<clear />`, nuget.org as the only source, every package (`*`) mapped to it. A private feed is added by mapping only its own package ID prefixes. It applies to the solution and the `scripts/` file-based apps alike. [Package source mapping](https://learn.microsoft.com/nuget/consume-packages/package-source-mapping)
- **Pinned .NET tools manifest**: `.config/dotnet-tools.json` pins `dotnet-ef`, the Aspire CLI (`aspire.cli`), ReportGenerator (CI coverage summaries) and ReSharper's command-line tools (`jb inspectcode`, the README's code-quality step), so migrations, `aspire run`/`aspire deploy` and CI use the same versions on every machine. The README and workflows run `dotnet tool restore` first. Pins follow the two-week rule. The workstation-wide Aspire CLI stays a prerequisite for creating the repo; the manifest governs the repo. A fresh clone needs no `aspire setup`: building the AppHost extracts the CLI bundle into `~/.aspire` itself, even with no Aspire CLI on the `PATH`.
- **Dependabot** (`--ci github` only): `.github/dependabot.yml` for the `nuget` (Central Package Management at the root), `github-actions` and `dotnet-sdk` (`global.json`) ecosystems. Weekly, grouped minor/patch updates, and `cooldown` of 14 days, so Dependabot itself enforces the "published at least two weeks earlier" rule. Whether Dependabot also updates the per-project `packages.lock.json` files, the per-script `*.cs.packages.lock.json` files and `.config/dotnet-tools.json` is not yet confirmed ([known gaps](../known-gaps.md)). If it doesn't, add a workflow that restores and commits the lock files on its PRs. Removed by `--ci none`.
- **`.boring.json`**: the template provenance file. It records the package, template, version and commit, the `-n` name and the content switches (`sampleModule`, `workflows`, `ci`), for a later upgrade script that regenerates the old and new template versions with the same values and merges the difference. `dotnet new` has no template-version symbol, so the package build (`Boring.Templates.csproj`, target `StampTemplateProvenance`) replaces the `0.0.0-source` placeholder with `PackageVersion` and fills in the commit from the SDK's Source Link property `SourceRevisionId`; a folder install keeps `0.0.0-source` and no commit. The switch values come from template conditionals in the file. `eng/verify-template.cs` checks the file in every case.
- `docs/`: `runbooks.md` (one section per alert, plus operational procedures and runtime settings), `data-handling.md` (personal data in telemetry and audit, retention, erasure), `external-services.md` (external HTTP clients, jobs and test doubles).

## Testing the template
- Template CI instantiates the defaults, each switch turned off on its own, all switches off and `--skip-restore` (`eng/verify-template.cs`), and runs on each output: build (incl. scripts), all test layers, the scripts' `--what-if`, `aspire publish` for dev and prod, PSRule and actionlint. Three of the eight switch combinations aren't instantiated ([Known gaps](../known-gaps.md)).
- Snapshot tests of generated file trees with **Microsoft.TemplateEngine.Authoring.TemplateVerifier** (template CI only; generated repos never reference it; [ADR 0026](../adr/0026-add-modules-with-a-generated-item-template.md)):
  - TemplateVerifier 11.x ships no default directory verifier. We plug in a small in-repo one through its documented `WithCustomDirectoryVerifier` hook: it compares the scrubbed output with committed snapshot files using MSTest `Assert`, and `UPDATE_SNAPSHOTS=1` rewrites them. Gap filled: snapshot write/compare. The snapshot folder is excluded from `Compile`.
  - **Verify stays pinned at 28.12.0** (MIT, TemplateVerifier's minimum) through central transitive pinning, with a Dependabot ignore for `Verify*` ≥ 33. Verify 33+ and Verify.MSTest 33+ are under the Open Source Maintenance Fee EULA, and their build-time SponsorCheck fails builds without a declared sponsorship or exemption. That doesn't fit "no commercial-licence packages". 32.0.1 is the last MIT release.
  - Revisit if a future TemplateVerifier raises its Verify minimum to 33 or later: then drop TemplateVerifier and assert generated file lists directly.
- `boring-module`: instantiate `boring --sample-module false`, add two modules, apply the printed catalog line, run the full suite; also assert the architecture test fails when the catalog line is missing.
- `bootstrap.cs --what-if` runs in CI against a fake configuration to keep its planning logic tested.


## Related decisions

- [ADR 0005: Enforce template decisions through build and CI](../adr/0005-enforce-template-decisions-through-build-and-ci.md)
- [ADR 0012: Deploy as a managed identity with OIDC and conditioned RBAC](../adr/0012-deploy-as-a-managed-identity-with-oidc.md)
- [ADR 0013: Register Entra applications as Bicep templates in the AppHost](../adr/0013-register-entra-applications-as-bicep.md)
- [ADR 0026: Add modules with a generated item template and post actions](../adr/0026-add-modules-with-a-generated-item-template.md)
- [ADR 0027: Write scripts as .NET file-based apps](../adr/0027-write-scripts-as-file-based-apps.md)
