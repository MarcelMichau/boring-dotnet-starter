# Developing the template

Agents working in this repository follow [AGENTS.md](../AGENTS.md); the rules there apply to people too.

## Repository layout

| Path | Contents |
|---|---|
| `template/Boring.Templates.csproj` | The template package. |
| `template/content/boring/` | The `boring` template. It's a buildable solution (`Starter.slnx`); `Starter` is replaced by the name given to `dotnet new`. |
| `template/content/boring/templates/module/` | The `boring-module` template each generated repository carries. `ModuleName` is replaced by the name given to `dotnet new boring-module`. |
| `template/tests/` | Snapshot tests of the `boring` template's output (TemplateVerifier). |
| `docs/design/` | The settled design: `decisions.md` summarises it, with one detailed doc per area. |
| `docs/build/` | One note per build phase: what landed, choices made inside the design, and deferred work. |
| `docs/spikes/` | The spike plan and one result file per spike. |
| `spikes/` | Throwaway code for each spike. |
| `eng/` | Verification tools, written as .NET [file-based apps](https://learn.microsoft.com/en-us/dotnet/core/sdk/file-based-apps). Code they share is in `eng/shared/`. |
| `.github/workflows/template-ci.yml` | Template CI runs snapshot tests, ReSharper InspectCode, and `eng/verify-template.cs` for each case with PSRule and actionlint. |

## Working on the template

Work on `template/content/boring/` as an ordinary solution: build, test and run it with `dotnet aspire run`. Template syntax (`//#if`, `<!--#if -->`) appears only where a switch changes the output, so the source still compiles.

The module template under `templates/module/` isn't in the solution. Its `ModuleNameModule.cs` and test files compile once generated. Its own conditionals (`#if (withExample)`) are wrapped in `//-:cnd:noEmit` … `//+:cnd:noEmit`, so the outer template leaves them for `boring-module`. The `workflows` conditionals belong to the outer template. Its configuration is `_template.config/*.json.in`, renamed on generation (S17).

Before committing, run:

- `dotnet eng/verify-template.cs -- [case ...]`. It packs and installs the template, then creates every switch combination. Each one must build with warnings as errors and pass its tests, and its scripts must build and run `--what-if`.
  - The `modules` and `orders-modules` cases also add modules with the generated `boring-module` template and apply the printed catalog line the way a person would. They then run everything again and check that a missing catalog line fails the architecture tests.
  - The `modules` case removes an unapplied example migration with EF 11, checks the snapshot and tests a replacement table against fresh SQL.
  - The `orders-modules` case adds an HTTP lookup, secret validation, a cached job and loopback system tests. Infrastructure checks verify the actual callers and vault grants. It also adds a Billing subscription and handler for `OrderPlacedV1` using the Orders Contracts project. Its system test checks delivery through the Service Bus emulator and verifies that replay creates only one Billing item.
  - It works in `~/.cache/boring-verify`, or `VERIFY_DIR` if set (outside the repository, on disk rather than a tmpfs). Each run deletes that folder first, so only the latest run stays on disk; a full run takes about 14 GB. Keep using the default rather than a fresh folder per run.
  - `VERIFY_INFRA=1` adds `aspire publish` for dev and prod, PSRule for Azure, and actionlint. These need pwsh with the PSRule modules, and actionlint or Docker.
  - Template CI runs one case per job.
- From `template/tests` run `dotnet test --project Boring.Templates.Tests` using that folder's test runner configuration. It compares the generated file tree, and the files the switches shape, with `Snapshots/`. When a change is intended, rerun with `UPDATE_SNAPSHOTS=1` and review the diff.
- `dotnet eng/negative-checks.cs -- template/content/boring Starter`. It breaks each guard rail in turn (architecture rules, analyzers, settings rules), checks that the build or tests fail, and then restores the tree, even when it's interrupted. Run it against a generated solution by passing that solution's directory and name.

## SQL integration test benchmark

For a local WSLc comparison of two and ten module test assemblies, follow the
[10b benchmark instructions](trials/ridgeline-sql-benchmark.md#reproduce). The benchmark uses a disposable
generated app and a separate template installation. It is optional and does not run in CI.

## Code quality

Run the [InspectCode command in the template README](../template/content/boring/README.md#code-quality) from `template/content/boring/` to inspect `Starter.slnx`. Template CI attaches the HTML report as the `resharper-inspectcode` artifact. Findings are advisory so they can be reviewed and fixed incrementally.

## Source comments

Keep source free of prose comments. Record durable rationale in [ADRs](adr/) and track implementation fixes in issues. The repository's [delete-comment skill](../.agents/skills/delete-comment/SKILL.md) describes the review.

Run `dotnet eng/comment-lint/check.cs` from anywhere in the repository; it needs only the .NET SDK. The check scans source, scripts, configuration, workflows, and checked-in snapshots. It skips `spikes/`, which holds throwaway code, and `.codegraph/`, which the CodeGraph tool writes. Template directives, shebangs, generated-code markers and PSRule synopsis metadata have executable or tooling roles and are exempt. The baseline tracks individual comment text per file. After removing comments, run `dotnet eng/comment-lint/check.cs -- --prune` to remove their entries.

## Design changes

Decisions in `docs/design/` are settled. When a spike or new information contradicts one, record the evidence and propose the change; edit the design docs only once it's approved. Date each approved change at the top of `decisions.md`.

## Build phases

The template is built in eight phases:

1. Skeleton
2. Orders sample module
3. Azure AppHost
4. Scripts and settings
5. CI/CD
6. Remaining Azure features
7. `boring-module` and template CI
8. End-to-end validation in Azure

Phases 1–7 are done, including the follow-ups through [phase 7h, template simplifications](build/phase-7h-template-simplifications.md). Each phase ends with a note in [docs/build/](build/), whose Deferred table hands work to later phases. When a phase lands, update the Implemented column of the feature table in the [README](../README.md).

## Spikes

Each spike proves one assumption before the phase that depends on it, with the smallest code that can. [The spike plan](spikes/spike-plan.md) orders them by risk and gives each a fallback.

Azure spikes run in `rg-spike-<nn>` resource groups. Tear each group down afterwards. Ask before creating an expensive SKU.
