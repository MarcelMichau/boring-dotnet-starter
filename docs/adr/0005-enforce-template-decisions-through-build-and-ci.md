# Enforce template decisions through build and CI

The NuGet template ships project dotfiles. Its PowerShell analysis script is template content, so the package suppresses install-script and missing-library warnings. Package-source mapping clears inherited feeds for reproducible restores. Adding a private feed requires mapping its owned prefixes explicitly.

File-based scripts share central package versions and isolate application build settings. Each script has its own lock file because by default all scripts in that directory share one. Unix shebangs require LF and UTF-8 without a BOM. SDK-published runtime containers use chiseled -extra images for ICU and time-zone data and run as the unprivileged app user.

The early template development exception approved on December 2, 2026 allowed Scalar to track the current release at the time of S09. Review that exception before the first template release.

Assembly metadata identifies the architecture layer without a naming heuristic. Hosts compose through the explicit module catalog. AppHost reads that catalog to construct infrastructure and excludes module assemblies from the Aspire resource model. Migration snapshots are ordered. Resolve parallel migration conflicts by re-scaffolding the later migration on the other branch’s model.

CI verifies generated variants. SQL-backed tests share a migrated container per assembly and create their own data. Coverage is reported without a merge threshold. SARIF upload is optional where code scanning is unavailable, and PSRule failures still gate infrastructure. TemplateVerifier uses a custom comparison backed by MSTest assertions so Verify can stay at its last MIT release.

PSRule for Azure 1.47.0 reads NSG rules from the parent resource's inline properties, so analysis folds Aspire's expanded child rules into that view. Its ARM evaluator also reads Entra's empty JSON permission list as an array containing an empty array. Analysis substitutes literal empty arrays in the compiled ARM copy for an empty module catalog. Aspire publishes the regular Bicep for both cases.

See [template design](../design/design-template.md), [testing design](../design/design-testing.md), [S17](../spikes/results/S17-post-actions.md), and [S18](../spikes/results/S18-file-based-scripts.md).
