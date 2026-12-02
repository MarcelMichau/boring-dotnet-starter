# S17 — `dotnet new` post actions

- **Date**: 2026-12-02
- **Outcome**: partial. All four points work, but two need a different mechanism from the one the design names, and one needs a licence-driven pin:
  1. `.slnx` is detected, but the built-in "add projects to solution" post action can't add a real module because of an SDK bug in `dotnet sln add`. A run-script post action with `--include-references false` works.
  2. The built-in "add reference" post action works against existing host projects.
  3. The outer template can generate an already-substituted inner template, with a rename trick.
  4. TemplateVerifier snapshot tests run headless (`CI=true`, no diff tool) under MSTest 4 on Microsoft.Testing.Platform. They need a custom directory verifier, and Verify must stay pinned to an MIT version.
- **Versions**: .NET SDK 11.0.100, `Microsoft.TemplateEngine.Authoring.TemplateVerifier` 11.0.100, MSTest.Sdk 4.5.3, Verify 28.12.0 (transitive, MIT).

## What was tested

[`spikes/S17-post-actions/`](../../../spikes/S17-post-actions/) is a template package (`Spike.S17.Templates`, `PackageType=Template`) with one solution template, `s17-boring` (`sourceName: Starter`). It holds `Starter.slnx` with solution folders, a building block, an Api and a Worker host, and a nested item template under `templates/module/` (`sourceName: ModuleName`) with an implementation project, a `.Contracts` project and two test projects. The Contracts project references the building block, as real modules will.

[`run.sh <workdir>`](../../../spikes/S17-post-actions/run.sh) packs with a unique version, installs, runs `dotnet new s17-boring -n Acme.Shop`, installs `./templates/module` from the generated repo, runs `dotnet new s17-module -n Billing --withExample true --allow-scripts yes` at the repo root, prints the solution and host project files, and builds with `-warnaserror`. The work directory has to be outside any folder that holds a `*.csproj` (see Surprises).

[`tests/`](../../../spikes/S17-post-actions/tests/) runs TemplateVerifier against `s17-boring` as an MSTest 4 test under `dotnet test` (MTP mode via `global.json`).

## Evidence

**Final run** (paths shortened):
```
=== templates registered from the package
S17 boring (spike)  s17-boring  [C#]  Spike            <- only one template; the nested one isn't registered
=== instantiate inner at repo root
Running command 'dotnet sln Acme.Shop.slnx add --include-references false src/Modules/Billing/Acme.Shop.Billing/Acme.Shop.Billing.csproj
  src/Modules/Billing/Acme.Shop.Billing.Contracts/... tests/Modules/Billing/Acme.Shop.Billing.Tests/... tests/Modules/Billing/Acme.Shop.Billing.IntegrationTests/...'...
Project `src\Modules\Billing\Acme.Shop.Billing\Acme.Shop.Billing.csproj` added to the solution.
... (4 projects)
Command succeeded.
Adding a project reference ...\src\Modules\Billing\Acme.Shop.Billing\Acme.Shop.Billing.csproj to project file ...\src\Hosts\Acme.Shop.Api\Acme.Shop.Api.csproj:
Reference `..\..\Modules\Billing\Acme.Shop.Billing\Acme.Shop.Billing.csproj` added to the project.
(same for Acme.Shop.Worker)
Description: Register the module in each host.
Manual instructions: Add 'builder.AddBilling();' to src/Hosts/Acme.Shop.Api/Program.cs and src/Hosts/Acme.Shop.Worker/Program.cs
=== build
Build succeeded.  0 Warning(s)  0 Error(s)
```
The resulting `Acme.Shop.slnx` has `/src/Modules/Billing/` and `/tests/Modules/Billing/` solution folders next to the existing `/src/BuildingBlocks/` and `/src/Hosts/`. The generated `BillingModule.cs` contains only the `withExample` branch, so the inner conditional survived the outer template and was evaluated by the inner one.

**The SDK bug** (`dotnet sln add`, both `.sln` and `.slnx`):
```
$ dotnet sln X.slnx add src/BuildingBlocks/X.SharedKernel/X.SharedKernel.csproj     # ok
$ dotnet sln X.slnx add src/Modules/Billing/X.Billing/X.Billing.csproj              # references SharedKernel
Project `src\Modules\Billing\X.Billing\X.Billing.csproj` added to the solution.
Solution folder 'src' already contains a project with the filename 'X.SharedKernel.csproj'.
exit 1        <- nothing saved
```
`--include-references` defaults to `true` in SDK 11 (`dotnet sln add --help`). Any add fails when a referenced project already sits in a solution folder. It also fails when two projects in one call share a reference, or when a listed project was already pulled in as a reference. With `--include-references false`, the same four-project call succeeds. The built-in post action (`D396686C-…`) has no way to pass that flag, so with the default it failed for the spike module exactly as above.

**TemplateVerifier**: `dotnet test` with `CI=true` passes against the committed snapshot in `tests/Snapshots/default/` (15 files, including `std-streams/stdout.txt`). After changing one string in the template source, the test fails with `Content differs: s17-boring/src/Hosts/Acme.Shop.Api/Program.cs` and the expected and actual lines. Restoring the string makes it pass again.

## Surprises / differences from the design docs

- **`.slnx` detection is fixed** (dotnet/sdk#48878 → #49541; #55048 in 11.0 preview 7 prefers a nearby `.slnx` over a parent `.sln`). The design's worry no longer applies. The real blocker is the `--include-references` bug above, which also breaks a plain printed `dotnet sln add` unless that command passes `--include-references false`.
- **Post-action arguments aren't substituted by default.** `ModuleName` stayed literal in `reference`, run-script `args` and manual instructions until I set `applyFileRenamesToArgs` (per argument) and `applyFileRenamesToManualInstructions: true`. Both are documented, since SDK 8.0.100, in the [post action registry](https://github.com/dotnet/sdk/blob/main/documentation/TemplateEngine/Post-Action-Registry.md). Text in the inner template that the *outer* template processed (`Starter` → `Acme.Shop`) is substituted normally. A glob such as `**/Starter.ModuleName.csproj` in `reference` also resolves through the creation effects; a plain relative path without `applyFileRenamesToArgs` doesn't.
- **`targetFiles` that aren't template outputs are a last resort.** The add-reference processor first looks for `targetFiles` among the creation effects. If it finds none, it searches for any `*.*proj` in the output folder **and every parent folder**, and only then uses `targetFiles` as literal paths. With the output folder at the repo root (no project file there) this works. But a `*.csproj` anywhere above the repo would silently receive the references. In the spike it first hit the template package's own `.csproj` one level up, and from the scratchpad folder it failed with `Access to the path 'C:\WINDOWS\TEMP' is denied`. The module template must be run at the repo root, which the README already says.
- **Nested templates need two tricks.** A nested `templates/module/.template.config/` is (a) registered by the NuGet package scanner as a second, unsubstituted template, and (b) excluded from the outer template's output. Renaming only the folder (`_template.config`) still gets it registered. What works: commit it as `templates/module/_template.config/template.json.in` and map it back with the outer template's `sources[].rename`. Inner `#if` conditionals must be wrapped in `//-:cnd:noEmit` … `//+:cnd:noEmit` so the outer template leaves them alone. The marker lines don't appear in the output. Non-C# files with inner conditionals (`.csproj`, `.json`) need the equivalent marker for their comment style; that's untested.
- **Run-script post actions hang CI without `--allow-scripts`.** With stdin closed, `dotnet new` loops forever on `Invalid input "". Please enter one of [Y(yes)|N(no)]`. `--allow-scripts yes` runs it. `--allow-scripts no` skips it and prints the exact, substituted command.
- **TemplateVerifier 11.x has no default directory verifier.** It throws `No directory verifier was configured…` and suggests `VerifyMSTest.Verifier.VerifyDirectory`. **Verify 33.0.0 and later, including Verify.MSTest 33.x, are no longer MIT.** Their licence is `OsmfEula.txt` (a "maintenance fee"), and a build-time `SponsorCheck` fails the build with SC021 unless a sponsorship or exemption is declared. Verify 32.0.1 is the last MIT release (found by bisecting nuspec licences). TemplateVerifier 11.0.100 only needs Verify ≥ 28.12.0 (MIT), so the spike keeps that version and passes a ~40-line snapshot comparer through the documented `WithCustomDirectoryVerifier` hook, using MSTest `Assert` only. Gap filled: snapshot write/compare. The rest of the transitive set is free: Argon 0.26.0 MIT, DiffEngine 15.9.0 MIT, DiffPlex 1.8.0 Apache-2.0, Verify.DiffPlex 3.1.2 MIT.
- **File paths from the content fetcher** are relative to the output folder when `OutputDirectory` is set. They're absolute otherwise. The comparer resolves both.
- **Snapshot `.cs` files get compiled** by the test project unless `Snapshots/**` is removed from `Compile`. Verify avoids this with `.verified.*` suffixes; the custom comparer needs the exclusion.
- MTP-only `dotnet test` needs `"test": { "runner": "Microsoft.Testing.Platform" }` in `global.json`, as the design already says. Without it: `Testing with VSTest target is no longer supported`.
- Environment only: the local NuGet cache had two half-extracted packages (`NU5037 … missing the required nuspec`). Deleting the folders fixed it.

## Proposed design changes (needs user approval)

**Status (2026-12-02):** 1, 2 and 3 approved and applied to `design-template.md` and `decisions.md` (3: the pin with the custom comparer, over the `OpenSource` exemption or dropping TemplateVerifier). 4: the bug is already reported as [dotnet/sdk#53825](https://github.com/dotnet/sdk/issues/53825), open and untriaged since April 2026 on 11.0 preview 2, with the same error message and `--include-references false` suggested as the workaround in a comment. No new issue needed. [dotnet/sdk#56314](https://github.com/dotnet/sdk/issues/56314) covers the default itself.

1. **`design-template.md`, `boring-module` post actions:**
   - *Add to solution*: a **run-script** post action (`3A7C4B45-…`) running `dotnet sln <Starter>.slnx add --include-references false <the four projects>` with `applyFileRenamesToArgs: ["args"]`, instead of the built-in add-to-solution post action. The README and template CI run `dotnet new boring-module -n <Name> --allow-scripts yes`. With `--allow-scripts no`, the exact command is printed instead. This replaces the old fallback note about `.slnx` detection.
   - *Host references*: the built-in add-reference post action, one per target (Api, Worker, MigrationService, ArchitectureTests), with `targetFiles` = the existing host project and `applyFileRenamesToArgs: ["reference"]`. It must run from the repo root, with no project file in that folder or above it.
   - *Registration lines*: display-manual-instructions with `applyFileRenamesToManualInstructions: true`, so they print `builder.AddBilling()` etc.
2. **`design-template.md`, generating the module template:** the outer template stores the inner config as `templates/module/_template.config/template.json.in` and renames it to `.template.config/template.json` via `sources[].rename`. Inner conditionals are wrapped in `//-:cnd:noEmit` … `//+:cnd:noEmit`, or the equivalent for other file types (verify in phase 7).
3. **`design-template.md` / `design-testing.md`, template snapshot tests:** keep `Microsoft.TemplateEngine.Authoring.TemplateVerifier`, but with a small in-repo directory verifier (`WithCustomDirectoryVerifier`, MSTest `Assert`, `UPDATE_SNAPSHOTS=1` to accept) instead of Verify.MSTest. **Pin `Verify` to 28.12.0 via central transitive pinning**, and add a Dependabot ignore rule for `Verify*` ≥ 33, because 33+ is under a maintenance-fee EULA. Alternative if you'd rather not pin: drop TemplateVerifier and assert generated file lists and build success directly.
4. ~~Optional: report the `dotnet sln add --include-references` bug to dotnet/sdk.~~ Already reported: dotnet/sdk#53825. A comment there could add that `dotnet new`'s add-to-solution post action can't pass the flag.

## Cleanup done

Nothing in Azure. Both template packages were uninstalled after every run (`dotnet new uninstall`). Work directories were outside the repo (`%LOCALAPPDATA%\Temp\boring-s17`, the TemplateVerifier temp output) and are throwaway. `bin/`, `obj/` and `TestResults/` were removed from the spike folder.
