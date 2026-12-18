# Template packaging and testing

For contributors working on the template package. See [contributing](contributing.md) for verification commands and [template options](reference/template-options.md) for the public interface.

## Key decisions

- **Module registration is explicit**: one line per module in `ModuleCatalog.All` (`src/Modules/Starter.Modules`), which every host and the AppHost loop over; `boring-module` prints that line, and an architecture test fails until every module is listed. No source generator.
- **Switches**: `--sample-module`, `--workflows`, `--ci` only. `--azure-short-name` only names Azure resources ([ADR 0030](adr/0030-name-azure-resources-with-caf-abbreviations.md)).
- **The module template is generated into the repository** with the solution name already substituted.
- **One-time setup ships as scripts written as .NET file-based apps** (`dotnet scripts/<name>.cs`, [reference](https://learn.microsoft.com/en-us/dotnet/core/sdk/file-based-apps)), so they're cross-platform and need nothing beyond the .NET SDK the template already requires (plus `gh` for the GitHub steps).

## Principles

- **Architecture is not switchable.** Switches exist only for genuinely optional parts; each one doubles the combinations to test.
- **No deployment values at template time.** Subscription, region, resource group, allowed IPs etc. are deploy parameters (GitHub Environment variables).
- **Generated output builds and passes all tests immediately**, for every combination of switches.

## Packages and templates

| Template | Short name | Type | Purpose |
| --- | --- | --- | --- |
| Boring .NET Starter | `boring` | solution | Creates the whole repository |
| Boring module | `boring-module` | item (multi-project) | Adds a new module to an existing repository |

- `boring` is distributed in one NuGet template package (`Boring.Templates`, `PackageType=Template`). Until it's published to NuGet, install it from a clone or a packed `.nupkg` ([Getting started](getting-started.md#install-the-template)); afterwards `dotnet new install Boring.Templates`.
- `boring-module` is generated into each repository (`templates/module/`), installed with `dotnet new install ./templates/module` (README step).
- How the outer template generates it ([ADR 0026](adr/0026-add-modules-with-a-generated-item-template.md)): the inner config is committed in the `boring` template as `templates/module/_template.config/template.json.in`. The outer template's `sources[].rename` maps it to `.template.config/template.json`. A nested `.template.config` would be registered as a second, unsubstituted template in the NuGet package and dropped from the output; renaming only the folder isn't enough. The outer template substitutes `Starter` in the inner template, as in any other file. Conditionals meant for the inner template are wrapped in `//-:cnd:noEmit` … `//+:cnd:noEmit` (or the equivalent comment style for non-C# files) so the outer template leaves them alone.
- `sourceName` = `Starter`: `dotnet new boring -n Acme.Shop` renames every `Starter.*` project, namespace and file to `Acme.Shop.*`.

## Testing the template

- Template CI instantiates the defaults, each switch turned off on its own, all switches off and `--skip-restore` (`eng/verify-template.cs`), and runs on each output: build (incl. scripts), all test layers, the scripts' `--what-if`, `aspire publish` for dev and prod, PSRule and actionlint. Three of the eight switch combinations aren't instantiated ([Known gaps](known-gaps.md)).
- Snapshot tests of generated file trees with **Microsoft.TemplateEngine.Authoring.TemplateVerifier** (template CI only; generated repos never reference it; [ADR 0026](adr/0026-add-modules-with-a-generated-item-template.md)):
  - TemplateVerifier 11.x ships no default directory verifier. We plug in a small in-repo one through its documented `WithCustomDirectoryVerifier` hook: it compares the scrubbed output with committed snapshot files using MSTest `Assert`, and `UPDATE_SNAPSHOTS=1` rewrites them. Gap filled: snapshot write/compare. The snapshot folder is excluded from `Compile`.
  - **Verify stays pinned at 28.12.0** (MIT, TemplateVerifier's minimum) through central transitive pinning, with an exact NuGet constraint and a Dependabot ignore for all `Verify` updates. Verify 33+ and Verify.MSTest 33+ are under the Open Source Maintenance Fee EULA, and their build-time SponsorCheck fails builds without a declared sponsorship or exemption. That doesn't fit "no commercial-licence packages". 32.0.1 is the last MIT release.
  - Revisit if a future TemplateVerifier raises its Verify minimum above 28.12.0: review the available options, including replacing TemplateVerifier with direct assertions on generated file lists.
- `boring-module`: instantiate `boring --sample-module false`, add two modules, apply the printed catalog line, run the full suite; also assert the architecture test fails when the catalog line is missing.
- `bootstrap.cs --what-if` runs in CI against a fake configuration to keep its planning logic tested.
