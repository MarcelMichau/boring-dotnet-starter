# Developing the template

Agents working in this repository follow [AGENTS.md](../AGENTS.md); the rules there apply to people too.

## Repository layout

| Path | Contents |
|---|---|
| `template/Boring.Templates.csproj` | The template package. |
| `template/content/boring/` | The `boring` template. It's a buildable solution (`Starter.slnx`); `Starter` is replaced by the name given to `dotnet new`. |
| `docs/design/` | The settled design: `decisions.md` summarises it, with one detailed doc per area. |
| `docs/build/` | One note per build phase: what landed, choices made inside the design, and deferred work. |
| `docs/spikes/` | The spike plan and one result file per spike. |
| `spikes/` | Throwaway code for each spike. |
| `eng/` | Verification scripts. |

## Working on the template

Work on `template/content/boring/` as an ordinary solution: build, test and run it with `dotnet aspire run`. Template syntax (`//#if`, `<!--#if -->`) appears only where a switch changes the output, so the source still compiles.

Before committing, run:

- `eng/verify-template.sh <work dir outside the repository>`. It packs and installs the template, then creates every switch combination. Each one must build with warnings as errors and pass its tests, and its scripts must build and run `--what-if`.
- `eng/negative-checks.sh template/content/boring Starter`. It breaks each guard rail in turn (architecture rules, analyzers, settings rules), checks that the build or tests fail, and then restores the tree. Run it against a generated solution by passing that solution's directory and name.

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

Phases 1–5 are done. Each phase ends with a note in [docs/build/](build/), whose Deferred table hands work to later phases. When a phase lands, update the Implemented column of the feature table in the [README](../README.md).

## Spikes

Each spike proves one assumption before the phase that depends on it, with the smallest code that can. [The spike plan](spikes/spike-plan.md) orders them by risk and gives each a fallback.

Azure spikes run in `rg-spike-<nn>` resource groups. Tear each group down afterwards. Ask before creating an expensive SKU.
