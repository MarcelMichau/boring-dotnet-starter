# 0029. Fail restore on NuGet package vulnerabilities

- **Status:** Accepted
- **Date:** 2026-12-15
- **Related:** [Contracts and CI](../reference/verification.md#nuget-package-auditing), [ADR 0005](0005-enforce-template-decisions-through-build-and-ci.md), [ADR 0027](0027-write-scripts-as-file-based-apps.md)

## Context

Package versions can acquire new advisories after their lock files are committed. The template needs the same audit policy during local and CI restores, including for file-based scripts, which have their own build props.

## Decision

Enable NuGet Audit with `NuGetAuditMode=all` and `NuGetAuditLevel=low` in both sets of build props. Treat `NU1901` through `NU1904` as errors so that the audit still blocks restore when general warnings-as-errors are disabled.

## Alternatives considered

- Rely on the SDK defaults and general warnings-as-errors. Explicit settings make the scope, threshold and severity policy visible in each generated repository.
- Run a separate vulnerability scan in GitHub Actions. Restore applies the same policy locally and in solutions generated without GitHub Actions.

## Consequences

NuGet checks package references and their dependency graph during restore. A newly published advisory can fail a locked restore even when the resolved package versions match the lock file.

## Evidence

On .NET SDK 11.0.101, a temporary NuGet feed supplied one advisory of each severity for a direct package and a transitive package. Builds of an SDK project and a file-based app using the template props both failed with all eight errors, with general warnings-as-errors disabled. A locked restore reproduced all eight errors. [NuGet Audit documentation](https://learn.microsoft.com/en-us/nuget/concepts/auditing-packages)
