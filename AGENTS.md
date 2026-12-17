# Boring .NET Starter

A `dotnet new` template for a "boring" modern .NET solution: Microsoft libraries and patterns first, Azure as the only target, Aspire wherever possible. One API and one Worker, structured as a modular monolith that scales to large, complex domains.

The template is feature complete. Work now is polish and fixes; keep each change small and verified.

## Where things are
- `docs/README.md`: the documentation index. Read it first.
- `docs/concepts/overview.md` explains the architecture. `docs/concepts/` and `docs/reference/` are authoritative for settled decisions and defaults. See `docs/reference/defaults.md` for the summary. `docs/architecture/` contains compatibility links only.
- `docs/adr/`: one architecture decision record per decision, with its evidence. `docs/adr/README.md` indexes them. See "Writing a new record" in `docs/contributing.md` for the format.
- `docs/known-gaps.md`: unverified items, test gaps, open questions and simplification candidates. Remove an item when you close it.
- `docs/getting-started.md` (using the template) and `docs/contributing.md` (working on it) hold the detail; keep `README.md` lean.
- `CHANGELOG.md`: every change a generated project may need to act on (breaking changes, migration recipes). Add an entry with each such change, under a heading that names the change.
- `template/`: the `Boring.Templates` package. `template/content/boring/` is the `boring` template and is itself a buildable solution (`Starter.slnx`).
- `eng/`: repository tooling as .NET [file-based apps](https://learn.microsoft.com/en-us/dotnet/core/sdk/file-based-apps), with shared code in `eng/shared/`. Write new tooling the same way, not in Bash or Python.

## Verifying a change
- `dotnet eng/verify-template.cs -- [case ...]` works in `~/.cache/boring-verify` (override with `VERIFY_DIR`; each run replaces the last, so don't pick a new folder per run). It packs, installs and instantiates the default, each switch turned off on its own, all switches off and `--skip-restore`, plus three cases that add modules with `boring-module` (including the `inventory` tutorial), then builds (warnings as errors), tests and builds the scripts. `VERIFY_INFRA=1` adds `aspire publish`, PSRule and actionlint.
- `template/tests/` holds the TemplateVerifier snapshot tests (`UPDATE_SNAPSHOTS=1` to accept).
- `dotnet eng/negative-checks.cs -- <solution dir> <root namespace>` proves the guard rails fail when violated.
- `dotnet eng/comment-lint/check.cs` checks the comment baseline, which may only shrink.
- `.github/workflows/template-ci.yml` runs them on GitHub.

## Rules
- **Decisions in `docs/concepts/` and `docs/reference/` are settled.** Don't change them silently. If new information contradicts a decision, stop, explain the evidence, propose the change, and wait for approval. Then record it as a new ADR and update the architecture docs to describe the current state (`docs/contributing.md`, "Changing a decision").
- **Docs describe the system, not the project history.** Don't add build phases, dated amendment logs or work-item references to the architecture docs or ADRs. History lives in git.
- **Microsoft first.** Microsoft libraries and tools first; free OSS only where Microsoft has no equivalent; **no commercial-licence packages** (MediatR, AutoMapper, FluentAssertions, MassTransit, …).
- Preserve the exact Verify 28.12.0 pin in `template/tests/Directory.Packages.props` during routine dependency updates. See [template maintenance](docs/template-maintenance.md) for the licensing constraint.
- **Use a library's documented capabilities before writing our own**; list any gap we fill.
- **Verify before coding.** The design was researched in Dec 2026 against Aspire 13.x–17 docs. Check current Microsoft Learn and aspire.dev docs for API names and behaviour, and record differences in the relevant ADR.
- **Azure costs money.** Experiments and verification runs use the user's personal subscription in throwaway resource groups. Ask before creating expensive SKUs (Service Bus Premium, zone-redundant resources, Dedicated Durable Task Scheduler). Tear down afterwards and confirm it.
- **Never put secrets in the repo**, in GitHub secrets for runtime use, or in Aspire deployment state that gets cached. Managed identity and OIDC everywhere.
- **Never edit a migration the template has shipped**; a schema change is a new migration plus a `CHANGELOG.md` recipe.
- Don't push or create remote resources (repos, environments, issues) without asking.

## Stack (summary; details in `docs/concepts/overview.md`)
- .NET 11, C# 15 (unions for expected failures), minimal APIs, EF Core + Azure SQL (schema per module), Azure Service Bus (outbox/inbox), Durable Task Scheduler, Azure Container Apps (workload profiles, custom VNet), Entra ID (Microsoft.Identity.Web), Microsoft.FeatureManagement + App Configuration (flags and runtime settings), Azure Monitor OpenTelemetry Distro, Asp.Versioning 10, Scalar, MSTest 4 + Microsoft.Testing.Platform + Aspire.Hosting.Testing, ArchUnitNET, PSRule for Azure, GitHub Actions + `aspire deploy`.

## Prerequisites on this workstation
- .NET 11 SDK, Aspire CLI (latest), an Aspire container runtime (WSLc is installed on Windows, select it with `$env:ASPIRE_CONTAINER_RUNTIME = 'wslc'`, or use Docker Engine inside WSL), Azure CLI (`az login`), GitHub CLI (`gh auth login`).

## Documentation impact

- Before finishing a change, check whether it affects the quickstart, template switches, generated defaults, API or event contracts, module conventions, tests or deployment. Update the affected pages in `docs/` and the generated instructions for affected switches together.
- Keep each explanation in one place. Link a guide to its concept and reference. Follow the decision rule above for changes to settled behaviour. Record breaking changes and migration steps in `CHANGELOG.md`.
- Check commands and complete examples in a fresh generated solution with the documented switches. Use `dotnet eng/verify-template.cs -- inventory` for the tutorial. Flag any unverified cloud steps.
- Follow `website/README.md` for publication, style, preview and release checks. Keep the latest Markdown in `docs/` and never edit generated site output.
