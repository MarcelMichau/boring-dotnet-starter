# 0027. Write scripts as .NET file-based apps

- **Status:** Accepted
- **Date:** 2026-12-02
- **Related:** [Template: setup scripts](../architecture/template.md), [ADR 0005](0005-enforce-template-decisions-through-build-and-ci.md)

## Context

Setup scripts such as `bootstrap.cs`, `teardown.cs` and `dev-token.cs`, and this repository's own tooling under `eng/`, call the Azure and Graph SDKs. They should be C#, share the solution's package versions, and run from a shell without a project file.

## Decision

- Scripts are .NET file-based apps with versionless `#:package` directives, resolved through central package management.
- `scripts/Directory.Build.props` doesn't import the solution's props, so analyzers, warnings-as-errors and test settings don't leak in. It turns off `PublishAot`.
- Each script commits its own lock file. The props set `RestorePackagesWithLockFile=true` and `NuGetLockFilePath=$(MSBuildProjectName).packages.lock.json`, and CI restores in locked mode.
- Scripts start with `#!/usr/bin/env -S dotnet --` and are LF without a BOM. `.gitattributes` sets `scripts/**/*.cs text eol=lf`, and `.editorconfig` sets `end_of_line = lf` and `charset = utf-8`.

## Alternatives considered

- **Bash, PowerShell or Python.** These would need a second toolchain and SDK set, and the repository's tooling rule is .NET first.

## Consequences

- A package without a central version fails clearly with `NU1010`.
- By default every script in a folder shares `scripts/packages.lock.json` and overwrites the others' entries, hence per-script lock files.
- A BOM breaks shebang execution outright. GNU `env -S` tolerates CRLF, but macOS wasn't tested, so the LF rule stays.
- Isolation covers `Directory.Build.props` only. If the solution ever adds a root `Directory.Build.targets`, `scripts/` needs its own.
- Central version changes were picked up without a cache clean on SDK 11.0.100.

## Evidence

Spike S18 (2026-12-02), on .NET SDK 11.0.100 on Windows 11 and Ubuntu (WSL2). A script and an app project resolved the same central version, and a changed version was picked up straight away. Removing the isolating props leaked a banned-API error into the script. Locked mode passed while unchanged and failed after a central version change. A Linux clone kept the exec bit and ran `./scripts/hello.cs --what-if`. A copy with a BOM failed.

The spike code was in `spikes/S18-file-based-scripts` up to commit `2129602`.
