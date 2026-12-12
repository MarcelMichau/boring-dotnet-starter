# Boring .NET Starter

A `dotnet new` template for a "boring" modern .NET solution: Microsoft libraries and patterns first, Azure as the only target, Aspire wherever possible. One API + one Worker, structured as a modular monolith that scales to large, complex domains.

**Current phase: building the template** (8-phase plan; phases 1–7 are done: skeleton, Orders sample module, Azure AppHost, scripts and settings, CI/CD, remaining Azure features, `boring-module` and template CI; then phase 7b, the post-review simplifications, phase 7c, messaging robustness, phase 7d, authorization extension points, phase 7e, template provenance, phase 7f, small defaults and hooks, phase 7g, FSG refresh follow-ups, [phase 7h, template simplifications](docs/build/phase-7h-template-simplifications.md), and [phase 7i, Ridgeline follow-ups](docs/build/phase-7i-ridgeline.md); see `docs/build/`). Remaining spikes run before the phases that depend on them. See `docs/spikes/spike-plan.md`.

## Where things are
- `docs/design/decisions.md` — the single summary of every decision, default and research finding. Start here.
- `docs/design/design-*.md` — one detailed design doc per area (layout, messaging, environments, API pipeline, testing, configuration, observability, audit, template).
- `docs/spikes/spike-plan.md` — the spikes, ordered by risk, with what each must prove and its fallback.
- `docs/spikes/results/` — one result file per spike (create as you go).
- `docs/build/` — one note per build phase: what landed, choices made inside the design, and what was deferred to which phase. When a phase lands, update the Implemented column of the feature table in `README.md`.
- `CHANGELOG.md` — every change a generated project may need to act on (breaking changes, migration recipes). Add an entry with each phase; never edit a migration the template has shipped.
- `docs/getting-started.md` (using the template) and `docs/developing.md` (working on it) hold the detail; keep `README.md` lean.
- `spikes/Sxx-name/` — throwaway code for each spike.
- `template/` — the `Boring.Templates` package; `template/content/boring/` is the `boring` template and is itself a buildable solution (`Starter.slnx`).
- `eng/` holds the repository's tooling as .NET [file-based apps](https://learn.microsoft.com/en-us/dotnet/core/sdk/file-based-apps), with shared code in `eng/shared/`; write new tooling the same way, not in Bash or Python.
- `dotnet eng/verify-template.cs -- [case ...]` — works in `~/.cache/boring-verify` (override with `VERIFY_DIR`; each run replaces the last, so don't pick a new folder per run); packs, installs and instantiates every switch combination (plus two cases that add modules with `boring-module`), then builds (warnings as errors), tests and builds the scripts; `VERIFY_INFRA=1` adds `aspire publish`, PSRule and actionlint. `template/tests/` holds the TemplateVerifier snapshot tests (`UPDATE_SNAPSHOTS=1` to accept). `dotnet eng/negative-checks.cs -- <solution dir> <root namespace>` proves the guard rails fail when violated. `dotnet eng/comment-lint/check.cs` checks the comment baseline. `.github/workflows/template-ci.yml` runs them on GitHub.

## Rules
- **Decisions in `docs/design/` are settled.** Don't change them silently. If a spike or new information contradicts a decision, stop, explain the evidence, propose the change, and wait for approval before editing the design docs.
- **Microsoft first.** Microsoft libraries/tools first; free OSS only where Microsoft has no equivalent; **no commercial-licence packages** (MediatR, AutoMapper, FluentAssertions, MassTransit, …).
- **Use a library's documented capabilities before writing our own**; list any gap we fill.
- **Verify before coding.** The design was researched in Dec 2026 (Aspire 13.x docs; Aspire 17 has since shipped). Check current Microsoft Learn / aspire.dev docs for API names and behaviour; record differences in the spike result.
- **Azure costs money.** Spikes run in the user's personal subscription in `rg-spike-<nn>` resource groups. Ask before creating expensive SKUs (Service Bus Premium, zone-redundant resources, Dedicated Durable Task Scheduler). Tear down after each spike and confirm it.
- **Never put secrets in the repo**, in GitHub secrets for runtime use, or in Aspire deployment state that gets cached. Managed identity and OIDC everywhere.
- Spike code is throwaway: smallest thing that proves the point. Result docs matter more than the code.
- Commit per spike with a clear message; don't push or create remote resources (repos, environments) without asking.

## Stack (summary — details in `docs/design/decisions.md`)
- .NET 11, C# 15 (unions for expected failures), minimal APIs, EF Core + Azure SQL (schema per module), Azure Service Bus (outbox/inbox), Durable Task Scheduler, Azure Container Apps (workload profiles, custom VNet), Entra ID (Microsoft.Identity.Web), Microsoft.FeatureManagement + App Configuration (flags, plus shared settings as per-deploy snapshots), Azure Monitor OpenTelemetry Distro, Asp.Versioning 10, Scalar, MSTest 4 + Microsoft.Testing.Platform + Aspire.Hosting.Testing, ArchUnitNET, PSRule for Azure, GitHub Actions + `aspire deploy`.

## Prerequisites on this workstation
- .NET 11 SDK, Aspire CLI (latest), an Aspire container runtime (WSLc is installed on Windows, select it with `$env:ASPIRE_CONTAINER_RUNTIME = 'wslc'`, or use Docker Engine inside WSL), Azure CLI (`az login`), GitHub CLI (`gh auth login`).
