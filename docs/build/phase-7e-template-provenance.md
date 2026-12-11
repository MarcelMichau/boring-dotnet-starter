# Phase 7e — Template provenance

- **Date**: 2026-12-11
- **Status**: built. `eng/verify-template.sh` passes every case; the template snapshots are updated.
- **Why**: issue #9's phase 1 item 5. A record of which template version and switches generated a repository costs
  nothing now and enables a later upgrade script: generate the old and new template versions with the same values,
  then three-way merge the difference into the project (the cruft/copier approach). That reaches hosts and AppHost
  Bicep, which packages never would. The user chose the file, its contents and the versioning in four questions; the
  decision is a dated entry at the top of `docs/design/decisions.md`, and `design-template.md` describes the file.
- **Done means**: every generated repository has a valid `.boring.json` with the right values, a packed template
  stamps its version and commit, the snapshot tests cover the file, and `eng/verify-template.sh` checks it.

## What landed

- `template/content/boring/.boring.json`: package, template, version, commit, name and switches. The name is `Starter`
  in the source, so the template's `sourceName` replacement writes the `-n` value. The switches use `//#if` template
  conditionals, so the source file is JSON with comments and the generated file is plain JSON. The package and
  template fields avoid the template identity (`Boring.Templates.Starter`), which `sourceName` would rename.
- `Boring.Templates.csproj` excludes the source file from the package's content and adds a stamped copy through
  `TargetsForTfmSpecificContentInPackage` (target `StampTemplateProvenance`). The target replaces the
  `"version": "0.0.0-source"` placeholder with `PackageVersion`, fills `"commit"` from `SourceRevisionId` (set by the
  SDK's built-in Source Link, `InitializeSourceControlInformation`), and fails the pack if the placeholder is missing.
- A folder install (`dotnet new install ./template/content/boring`, what the README shows while the package isn't
  published) records `0.0.0-source` and no commit.
- `eng/verify-template.sh` checks the file in every case: valid JSON, the packed version, a 40-character commit, the
  name and the switches the case passed. The snapshot tests keep the file's content (`0.0.0-source`, from the folder).
- The generated README has a short "Template provenance" section.

## Deferred

- The upgrade script itself, and provenance for modules added with `boring-module` (name, `withExample`, template
  version), designed together when it's clear what the script needs.
