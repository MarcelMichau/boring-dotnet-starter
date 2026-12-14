# 0005. Enforce template decisions through build and CI

- **Status:** Accepted
- **Date:** 2026-12-07
- **Related:** [Template](../reference/template-options.md), [Testing](../concepts/testing.md), [ADR 0023](0023-check-infrastructure-with-psrule.md), [ADR 0026](0026-add-modules-with-a-generated-item-template.md), [ADR 0027](0027-write-scripts-as-file-based-apps.md)

## Context

A rule that only lives in a document drifts. Wherever a decision can be checked by the build, a test or CI, the template checks it, both in generated projects and in this repository's own verification.

## Decision

**Packaging and restore.**

- The NuGet template ships project dotfiles. Its PowerShell analysis script is template content, so the package suppresses the install-script and missing-library warnings.
- Package-source mapping clears inherited feeds for reproducible restores. Adding a private feed means explicitly mapping the package prefixes it owns.

**Scripts and images.**

- File-based scripts share central package versions and isolate themselves from application build settings. Each script has its own lock file, because by default every script in a directory shares one.
- Unix shebangs require LF and UTF-8 without a BOM.
- SDK-published runtime containers use chiseled `-extra` images, for ICU and time-zone data, and run as the unprivileged app user.

**Package currency.** An early-development exception approved on 2026-12-02 lets Scalar, and since 2026-12-10 every package and tool, track the current release instead of waiting two weeks. Review it before the first template release.

**Architecture.**

- Assembly metadata identifies each project's architecture layer without a naming heuristic.
- Hosts compose through the explicit module catalog. The AppHost reads that catalog to build infrastructure and excludes module assemblies from the Aspire resource model.
- Migration snapshots are ordered. Resolve parallel migration conflicts by re-scaffolding the later migration on the other branch's model.

**CI.**

- CI verifies generated variants.
- SQL-backed tests share a migrated container per assembly and create their own data.
- Coverage is reported without a merge threshold.
- SARIF upload is optional where code scanning is unavailable, and PSRule failures still gate infrastructure.
- TemplateVerifier uses a custom comparison backed by MSTest assertions, so Verify can stay at its last MIT release.

**PSRule workarounds.**

- PSRule for Azure 1.47.0 reads NSG rules from the parent resource's inline properties, so analysis folds Aspire's expanded child rules into that view.
- Its ARM evaluator reads Entra's empty JSON permission list as an array holding an empty array. For an empty module catalog, analysis substitutes literal empty arrays in the compiled ARM copy.
- Aspire publishes the regular Bicep in both cases.

## Consequences

- Breaking a guard rail fails the build or the tests. `eng/negative-checks.cs` proves each one does.
- The package-currency exception is temporary and must be resolved before release.
