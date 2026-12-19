# Contributing

How this repository is laid out, how to change the template safely, and how to verify a change before committing. Agents working here follow [AGENTS.md](../AGENTS.md); the rules there apply to people too.

For documentation changes, follow the [authoring and release guide](../website/README.md).

## Repository layout

| Path | Contents |
|---|---|
| `template/Boring.Templates.csproj` | The template package. |
| `template/content/boring/` | The `boring` template. It's a buildable solution (`Starter.slnx`); `Starter` is replaced by the name given to `dotnet new`. |
| `template/content/boring/templates/module/` | The `boring-module` template each generated repository carries. `ModuleName` is replaced by the name given to `dotnet new boring-module`. |
| `template/tests/` | Snapshot tests of the `boring` template's output (TemplateVerifier). |
| `eng/` | Repository tooling, written as .NET [file-based apps](https://learn.microsoft.com/en-us/dotnet/core/sdk/file-based-apps). Code they share is in `eng/shared/`. Write new tooling the same way, not in Bash or Python. |
| `docs/` | This manual. Start at [docs/README.md](README.md). |
| `CHANGELOG.md` | Changes a generated project may need to act on. |
| `.github/workflows/template-ci.yml` | Template CI runs snapshot tests, ReSharper InspectCode and the template verification matrix with PSRule and actionlint. |
| `.github/workflows/docs-ci.yml` | Documentation CI checks the website and runs the Inventory tutorial against a fresh solution. |

## Working on the template

Work on `template/content/boring/` as an ordinary solution: build, test and run it with `dotnet aspire run`. Template syntax (`//#if`, `<!--#if -->`) appears only where a switch changes the output, so the source still compiles.

The module template under `templates/module/` isn't in the solution. Its `ModuleNameModule.cs` and test files compile once generated. Its own conditionals (`#if (withExample)`) are wrapped in `//-:cnd:noEmit` … `//+:cnd:noEmit`, so the outer template leaves them for `boring-module`. The `workflows` conditionals belong to the outer template. Its configuration is `_template.config/*.json.in`, renamed on generation ([ADR 0026](adr/0026-add-modules-with-a-generated-item-template.md)).

To try the packaged template by hand, install it into a custom hive: `dotnet new install <package> --debug:custom-hive <dir>`, passing the option and its value as separate arguments. Installing a folder into the global hive shadows the packaged template.

### Packing a reproducible package

`.boring.json` and `.boring-module.json` record the commit the package was packed from, taken from the SDK's [source revision](https://learn.microsoft.com/dotnet/core/project-sdk/msbuild-props#sourcerevisionid). Pack from a clean checkout:
- Uncommitted edits record the same commit as their base.
- Folder installs, and exports without Git metadata, record an empty commit. For an export of a known commit, pass `-p:SourceRevisionId=<full commit SHA>`. Packing accepts only 40 hexadecimal characters, and when it detects a Git checkout the value must match the current commit. Without Git metadata it can check only the format, so verify the commit before exporting.
- For a trial with unpublished edits, keep the package and record the tree hash separately. A tree hash can't identify a commit to check out.

## Verifying a change

Run these before committing.

**Generated solutions.** Run `dotnet eng/verify-template.cs` for every case or pass names in the order you want, as in `dotnet eng/verify-template.cs -- default minimal`. The verifier packs and installs the template, then creates one solution per case. Each must build with warnings as errors and pass its tests, and its scripts must build and run `--what-if`.

- Eight cases cover every combination of the sample module, workflows and GitHub CI. Use `default` for all three, `no-sample`, `no-workflows` or `no-ci` to omit one, `no-sample-no-workflows`, `no-sample-no-ci` or `no-workflows-no-ci` to omit two, and `minimal` to omit all three.
- The `skip-restore` case checks the default template with `--skip-restore`.
- The `modules`, `orders-modules` and `inventory` cases also add modules with the generated `boring-module` template and apply the printed catalog line the way a person would. They then run everything again and check that a missing catalog line fails the architecture tests.
- The `modules` case removes an unapplied example migration with EF 11, checks the snapshot and tests a replacement table against fresh SQL.
- The `orders-modules` case adds an HTTP lookup, secret validation, a cached job and loopback system tests. Infrastructure checks verify the actual callers and vault grants. It also adds a Billing subscription and handler for `OrderPlacedV1` using the Orders Contracts project. Its system test checks delivery through the Service Bus emulator and verifies that replay creates only one Billing item.
- Run `dotnet eng/verify-template.cs -- inventory` to check the [Inventory tutorial](tutorials/inventory.md). It applies the C# blocks from the lessons to a fresh default solution, generates the migration and runs the tests, including duplicate delivery through the emulator. Keep the edits in [InventoryTutorial.cs](../eng/shared/InventoryTutorial.cs) aligned with the instructions between code blocks. Documentation CI runs this check separately from the static site build.
- The verifier works in `~/.cache/boring-verify`, or `VERIFY_DIR` if set. Use a dedicated folder on disk outside the repository. Each run replaces the previous contents. Allow about 20 GB for a full run.
- `VERIFY_INFRA=1` adds `aspire publish` for dev and prod, PSRule for Azure, and actionlint. These need pwsh with the PSRule modules, and actionlint or Docker. It also checks that the output declares every globally unique Azure resource type the switches call for, the hand-written scheduler and its private endpoint included when workflows are on, and that each name uses the app segment and one non-zero suffix length. The `default` case then generates a second solution with `--azure-short-name contoso-supply-chain` and publishes it without building or testing it. Its names must use the shortened segment `contoso-sup`.
- Run verification on its own. A verification build and a test build running at the same time have deadlocked MSBuild and the compiler server.
- Template CI runs every case except `inventory`, one per job, with `VERIFY_INFRA=1`. Its discovery step uses `dotnet eng/verify-template.cs -- --matrix-output "$GITHUB_OUTPUT"` to append the matrix to the GitHub Actions output file. This option takes no case names and leaves the verification directory untouched.

**Snapshots.** From `template/tests`, run `dotnet test --project Boring.Templates.Tests` using that folder's test runner configuration. It compares the generated file tree, and the contents of the files the switches shape, with `Snapshots/`. Contents are kept only for switch-shaped files; the tree catches added and missing files, and verification checks the rest builds and passes. When a change is intended, rerun with `UPDATE_SNAPSHOTS=1` and review the diff.

**Guard rails: `dotnet eng/negative-checks.cs -- template/content/boring Starter`.** It breaks each guard rail in turn (architecture rules, analyzers, settings rules), checks that the build or tests fail, and then restores the tree, even when it's interrupted. Run it against a generated solution by passing that solution's directory and name. It reports rather than fails, so it isn't in CI.

**Comments: `dotnet eng/comment-lint/check.cs`.** See [Source comments](#source-comments).

## SQL integration test benchmark

`eng/benchmark-sql.cs` measures how SQL-backed integration tests scale with module count, and how far `--max-parallel-test-modules` bounds memory. The results and their limits are recorded in [ADR 0017](adr/0017-share-one-sql-container-per-test-assembly.md). It's optional and doesn't run in CI.

Use Windows with the repository prerequisites and an idle WSLc session; the tool checks that the session starts empty, and the session should stay dedicated to the benchmark while it runs. Choose a new scratch path outside the checkout, with room for ten SQL containers plus test processes:

```powershell
$work = Join-Path ([System.IO.Path]::GetTempPath()) ("boring-sql-" + [guid]::NewGuid().ToString("N"))
dotnet eng/benchmark-sql.cs -- $work prepare
dotnet eng/benchmark-sql.cs -- $work default 2 overlap interrupt
dotnet eng/benchmark-sql.cs -- $work extend
dotnet eng/benchmark-sql.cs -- $work default 2 5
```

- `prepare` packs this checkout, generates an app without Orders or workflows and adds two `boring-module --with-example` modules. It uses an isolated `DOTNET_CLI_HOME` and instruments only the scratch app.
- `extend` grows the same app from two to ten modules. Repeat timing modes as needed before or after extending.
- `overlap` runs the two-module suite twice at once. `interrupt` makes the Billing test host exit abruptly after SQL starts.
- Numeric modes pass `--max-parallel-test-modules` to each runner.
- Each result directory contains `summary.txt`, `samples.csv` (elapsed seconds, running containers, total MiB) and per-run logs. The scratch directory is disposable afterwards.

## Code quality

Run the [InspectCode command in the template README](../template/content/boring/README.md#code-quality) from `template/content/boring/` to inspect `Starter.slnx`. Template CI attaches the HTML report as the `resharper-inspectcode` artifact. Findings are advisory, so they can be reviewed and fixed incrementally.

## Source comments

Keep source free of prose comments. Record lasting rationale in an [ADR](adr/README.md) and track implementation fixes in issues. The repository's [delete-comment skill](../.agents/skills/delete-comment/SKILL.md) describes the review.

`dotnet eng/comment-lint/check.cs` runs from anywhere in the repository and needs only the .NET SDK. It scans source, scripts, configuration, workflows and checked-in snapshots, and skips `.codegraph/`, which the CodeGraph tool writes. Template directives, shebangs, generated-code markers and PSRule synopsis metadata have executable or tooling roles and are exempt. The baseline tracks individual comment text per file and may only shrink: editing a comment counts as adding one. After removing comments, run `dotnet eng/comment-lint/check.cs -- --prune` to remove their entries.

## Recording changes for generated projects

Every change a generated project may need to act on gets an entry in [CHANGELOG.md](../CHANGELOG.md) under *Unreleased*, grouped under a heading that names the change. Mark **Breaking** changes and give a **Migration** recipe where projects must act. Never edit a migration the template has shipped: a building-block schema change is a new migration plus a recipe.

When a change adds, removes or completes a feature, update the feature list in the [README](../README.md) and, if it closes one, remove the item from [Known gaps](known-gaps.md).

## Changing a decision

Decisions in [Concepts](concepts/overview.md) and [Reference](reference/defaults.md) are settled. When new evidence contradicts one, record the evidence, propose the change and wait for approval before editing the architecture docs. Once it's approved:

1. [Write a new ADR](#writing-a-new-record) with the context, the decision, the alternatives and the evidence. If it replaces an earlier record, mark that one superseded.
2. Update the affected architecture docs and the [overview](concepts/overview.md) so they describe the system as it now is. They describe the current state, not its history.
3. Add a `CHANGELOG.md` entry if generated projects are affected.

When a decision rests on an untested assumption about Azure or a tool, prove it first with the smallest throwaway build that can, and record the result as the ADR's evidence. Don't commit the throwaway code.

## Writing a new record

Give the record the next number and link it once from the [decision index](adr/README.md). Follow the structure of records from 0010 onwards.

```markdown
# NNNN. Decision as a short imperative sentence

- **Status:** Proposed | Accepted | Superseded by [NNNN](...)
- **Date:** YYYY-MM-DD
- **Related:** links to architecture docs and other records

## Context
## Decision
## Alternatives considered
## Consequences
## Evidence
```

Never rewrite an accepted record's decision. If a decision changes, write a new record and mark the old one superseded. Keep records free of build-phase or work-item references: they describe the system, not the project plan. Source comments that explain lasting rationale belong in a record, not in the code ([Contributing](#source-comments)).

See [template packaging and testing](template-maintenance.md) for the package layout and snapshot verifier.

## Working in Azure

Azure costs money. Experiments and verification runs go in the user's personal subscription, in throwaway resource groups. Ask before creating expensive SKUs: Service Bus Premium, zone-redundant resources, Dedicated Durable Task Scheduler. Arm a teardown that doesn't depend on the session before provisioning, tear everything down afterwards, and confirm that nothing remains, including soft-deleted Key Vaults and App Configuration stores and Entra app registrations.

## Gotchas

- **Lock files after adding a module.** The hosts' and tests' `packages.lock.json` gain the module, and CI restores in locked mode (`CI=true`). Commit the updated lock files with the module.
- **`ProjectReference Update` with a glob** applies to references added later in the file, so `dotnet reference add` from a post action needs no follow-up edit. The architecture tests' project-file reader skips `Update` items.
- **An empty options class** needs a hand-written validator, because the options validator generator refuses a class with no properties (`SYSLIB1203`). Switch to `[OptionsValidator]` once it has a property.
- **Logging in tests.** The `Testing` environment's Warning default hides Information logs from a fake logger unless the logger has its own filter.
- **Startup validation in tests.** .NET 11 marks `IStartupValidator` obsolete (`SYSLIB0066`); use `IAsyncStartupValidator`.
- **`dotnet tool restore`** with several tools and an empty tool cache can misattribute commands ([dotnet/sdk#53783](https://github.com/dotnet/sdk/issues/53783)). The generated `restore-tools.cs` retries for that reason.
- **Aspire writes non-string Bicep parameters as `''`** in published output, so templates take strings and convert them ([ADR 0013](adr/0013-register-entra-applications-as-bicep.md)).
