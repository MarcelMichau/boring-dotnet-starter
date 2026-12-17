# 0026. Add modules with a generated item template and post actions

- **Status:** Accepted
- **Date:** 2026-12-02
- **Related:** [Template: the module template](../reference/module-template.md), [ADR 0008](0008-compose-modules-and-jobs-from-explicit-declarations.md)

## Context

Each generated repository carries `boring-module`, an item template with the solution's names already substituted. Running it should add a module's projects to the `.slnx`, reference the module from the catalog, and print anything left to do. The template's output also needs snapshot tests in CI.

## Decision

- The outer `boring` template stores the module template's configuration as `templates/module/_template.config/template.json.in`. Its `sources[].rename` maps that file to `.template.config/template.json`.
- Inner conditionals are wrapped in `//-:cnd:noEmit` … `//+:cnd:noEmit`, so the outer template leaves them for `boring-module`.
- Projects are added by a **run-script** post action running `dotnet sln <Name>.slnx add --include-references false …`. People and CI run `dotnet new boring-module -n <Name> --allow-scripts yes`.
- The built-in add-reference post action references the module from the module catalog (`Starter.Modules`), the only project that references modules, with `applyFileRenamesToArgs`. A restore post action follows.
- The one line to add to `ModuleCatalog.All` is printed through display-manual-instructions with `applyFileRenamesToManualInstructions: true`. The architecture tests fail until it is added.
- `boring-module` runs from the repository root.
- Snapshot tests use `Microsoft.TemplateEngine.Authoring.TemplateVerifier` with a small in-repo directory verifier (`WithCustomDirectoryVerifier`, MSTest `Assert`, `UPDATE_SNAPSHOTS=1` to accept). Verify is pinned to 28.12.0 through central transitive pinning, and Dependabot ignores all updates to `Verify`.

## Alternatives considered

- **The built-in add-to-solution post action.** It detects `.slnx` now, but it can't pass `--include-references false`. With the SDK 11 default, `dotnet sln add` fails whenever a referenced project already sits in a solution folder ([dotnet/sdk#53825](https://github.com/dotnet/sdk/issues/53825)).
- **Printed `dotnet sln add` and `dotnet reference add` instructions** only. This was the fallback, and wasn't needed.
- **Verify.MSTest**, or a newer Verify with an exemption. Verify 33.0.0 and later are under a maintenance-fee EULA, and a build-time check fails without a sponsorship. Verify 32.0.1 is the last MIT release.
- **Dropping TemplateVerifier** and asserting file lists directly. This would have lost snapshot diffs.

## Consequences

- A nested `.template.config` would be registered by the package scanner as a second, unsubstituted template, and dropped from the outer output. The rename avoids both.
- Without `--allow-scripts`, a run-script post action makes `dotnet new` loop forever on a prompt when stdin is closed. `--allow-scripts no` prints the exact command instead.
- Post-action arguments aren't substituted unless `applyFileRenamesToArgs` and `applyFileRenamesToManualInstructions` are set.
- If no `targetFiles` match the creation effects, the add-reference processor searches the output folder **and every parent** for project files. A `*.csproj` above the repository would silently receive references.
- Snapshot `.cs` files must be excluded from `Compile` in the test project.
- `dotnet test` on Microsoft.Testing.Platform needs `"test": { "runner": "Microsoft.Testing.Platform" }` in `global.json`.

## Evidence

Spike S17 (2026-12-02), on .NET SDK 11.0.100, TemplateVerifier 11.0.100 and MSTest.Sdk 4.5.3. A packed template generated a solution. Its generated module template added four projects to the `.slnx` under the right solution folders, added project references, printed substituted instructions, and built with warnings as errors. The spike referenced the hosts directly; the single module catalog replaced that on 2026-12-04. Only one template was registered from the package. A snapshot test failed on a changed string and passed again once it was restored.

The spike code was in `spikes/S17-post-actions` up to commit `2129602`.
