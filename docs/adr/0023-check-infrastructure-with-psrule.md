# 0023. Check infrastructure with PSRule over the published ARM

- **Status:** Accepted
- **Date:** 2026-12-03
- **Related:** [Testing: infrastructure checks](../reference/verification.md#layer-7--infrastructure-checks-psrule-for-azure), [ADR 0005](0005-enforce-template-decisions-through-build-and-ci.md)

## Context

The generated infrastructure should meet Azure's Well-Architected baseline, checked in CI and blocking merges. The check runs on `aspire publish` output for both environments. It was kept on a review condition: drop it if it proved noisy with false positives that the AppHost couldn't fix.

## Decision

- CI runs `aspire publish --environment dev|prod`, then `.ps-rule/analyse.ps1` with the `PSRule` and `PSRule.Rules.Azure` modules and the `Azure.Default` baseline. The check is blocking, and results go to code scanning as SARIF.
- The script compiles `main.bicep`, and each compute module it doesn't reference, to ARM JSON. It generates placeholder values for parameters without defaults and expands everything in a resource group named `psrule-<env>`.
- Suppressions are `SuppressionGroup` resources in `.ps-rule/`, scoped to an environment through the `psrule-<env>` resource group ID, each with a justification. `ps-rule.yaml` keeps only the configuration.
- Findings are fixed in the AppHost where possible.

## Alternatives considered

- **The `microsoft/ps-rule` action with `.bicepparam` expansion.** Expansion lost most of `main.bicep`'s resources: 6 objects instead of 79.
- **Suppressing by name in `ps-rule.yaml`.** It can only match target names, and Aspire's names carry a hash.

## Consequences

- Gap filled: Aspire emits NSG rules as child `securityRules` resources, but `Azure.NSG.LateralTraversal` reads only inline `properties.securityRules`. The script copies child rules inline before analysis. A negative check proves the rule still fails without the deny rules.
- New compute-module parameters need a placeholder. Three name patterns need typed values: `*_id`, `*port` and `*allowed_ips`. An expansion error fails the run, so a new shape is noticed.
- The Entra templates' Graph resources drop out of expansion silently and need no exclusion.
- PSRule 2.9 fails the whole run on a `SuppressionGroup` without an `if`, so global groups use `if: { field: type, exists: true }`.
- `ruleSuppressed` is `Ignore`. The suppression file is the reviewed list.
- SARIF upload needs a public repository or GitHub Code Security, so the upload step continues on error. The PSRule step remains the gate.
- PSRule 1.47 reads Entra's empty permission list as an array holding an empty array. The script substitutes literal empty arrays in the compiled copy for an empty module catalog.

## Evidence

Spike S14 (2026-12-03), on PSRule 2.9.0 and PSRule.Rules.Azure 1.47.0. The first run had 35 failures in dev and 34 in prod across 25 rules. These were fixed in the AppHost, for example TLS 1.2, Key Vault network ACLs, NSG SSH/RDP denies, no anonymous blob access and prod App Configuration purge protection, or suppressed with justification. The result was 0 failed and 0 errored over 85 dev and 90 prod resources, in about 15 seconds per environment. The review condition was met, so PSRule stays.

The spike's analysis script became the template's `.ps-rule/analyse.ps1`.
