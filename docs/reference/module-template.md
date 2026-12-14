# Module template

Install the solution’s own template before generating a module. See [Add a module](../guides/add-a-module.md) for the full procedure and [template options](template-options.md) for the switches.

## Adding a module: `boring-module`

For a module named Billing the template creates these projects.

```text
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

```text
dotnet new boring-module -n Billing --allow-scripts yes
```

1. Add the four projects to `Acme.Shop.slnx` with a **run-script** post action: `dotnet sln Acme.Shop.slnx add --include-references false <the four projects>`. The built-in "add projects to solution" post action can't be used. `.slnx` detection works, but `dotnet sln add` defaults to `--include-references true`, and that fails (and saves nothing) whenever a referenced project, such as a building block, is already in a solution folder ([dotnet/sdk#53825](https://github.com/dotnet/sdk/issues/53825)). The post action can't pass the flag. Run-script post actions need `--allow-scripts yes`. Without it, `dotnet new` prompts, and with stdin closed (CI) it loops forever, so the README and template CI always pass it. `--allow-scripts no` skips the step and prints the exact command.
2. Reference the module from the **module catalog** project (`src/Modules/Starter.Modules`) with the built-in "add reference" post action: `targetFiles` = the catalog project, `reference` = the new module project with `applyFileRenamesToArgs: ["reference"]`. The processor first searches for a project file in the output folder and its parents, so the template must run from the repository root, where there is none. The catalog is the only project that references modules: the hosts and the AppHost reference the catalog (the AppHost with `IsAspireProjectResource="false"`), so no host project changes.
3. Restore.
4. **Print the catalog line** to add, via the "display manual instructions" post action with `applyFileRenamesToManualInstructions: true`, so the real module name appears. Post-action arguments and instructions aren't substituted without these flags. The line is `new Acme.Shop.Billing.BillingModule(),` in `ModuleCatalog.All` (fully qualified, so it needs no `using`), then `UPDATE_SNAPSHOTS=1` for the contract tests (the OpenAPI document gains the module's endpoints).

**Safety net**: architecture tests (rule 19 in [Testing](architecture-tests.md#layer-4--architecture-tests-starterarchitecturetests-archunitnet)). Every module project in the `.slnx` is referenced by the catalog project; every module assembly has exactly one public `IModule` class, listed exactly once in `ModuleCatalog.All`, with a unique name; and no host project references a module directly. The tests fail with a message naming the line or command to add. A module's `IModule` hooks for the API, the Worker and the MigrationService have no default, so a module can't forget one; jobs and workflows are optional.
