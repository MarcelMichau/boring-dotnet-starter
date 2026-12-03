# Phase 5 — CI/CD, PSRule, contract tests and the smoke test

- **Date**: 2026-12-03
- **Done means**:
  - the generated repository's workflows run green on GitHub, except for the documented code-scanning limit of a private repository;
  - PSRule gates dev and prod;
  - the contract tests catch OpenAPI drift and breaking event changes;
  - the smoke test runs as a Container Apps Job;
  - spikes S14 and S16 are recorded.

## What landed

### PSRule for Azure (S14)
- `ps-rule.yaml` holds the configuration; `.ps-rule/Starter.Suppressions.Rule.yaml` holds the justified `SuppressionGroup`s, scoped by environment. [S14](../spikes/results/S14-psrule.md) has the table.
- `.ps-rule/analyse.ps1` covers `main.bicep` and every compute module `main.bicep` doesn't reference:
  1. compiles each to ARM JSON and generates placeholder parameters;
  2. expands them with the resource group named `psrule-<env>`;
  3. folds Aspire's child NSG rules into `properties.securityRules`;
  4. runs `Assert-PSRule` with `Azure.Default` and SARIF output.
- **AppHost hardening from the findings:**
  - Service Bus TLS 1.2;
  - the Key Vault firewall (deny, no bypass) and explicit soft delete;
  - outbound deny rules for SSH and RDP on every subnet;
  - no default outbound access from the private-endpoint subnet;
  - no anonymous blob access on Aspire's SQL deployment-script storage account;
  - App Configuration purge protection in prod (approved with S14).

### Contract tests (`tests/Starter.ContractTests`, layer 5)
- **OpenAPI drift.** The in-process API (`ApiFactory`, no Docker) serves `/openapi/v1.json`, which must equal the committed `openapi/v1.json`. `UPDATE_SNAPSHOTS=1` rewrites it.
- **Integration-event schemas.**
  - Each `IIntegrationEvent` in a `*.Contracts` assembly is exported with `JsonSchemaExporter` from its module's own source-generated `JsonSerializerContext`, so the schema is what goes on the wire. It is committed as `contracts/<subject>.schema.json`.
  - The compatibility check reports removed properties, changed `type`, `format` or `enum`, and newly required properties, recursing into nested objects and array items.
  - It compares against `CONTRACTS_BASELINE` (in CI, the base branch's `contracts/`), or the committed snapshots locally. Update mode refuses a breaking change.
  - A snapshot without an event fails. Update mode deletes it.
- **Template variants.** `--sample-module false` gets `openapi/v1.json` from `.template.config/variants/` (no paths) and no `contracts/`.

### Smoke test (S16)
- **The Worker's `job <name>` mode** (`Starter.Worker/Jobs`) builds a minimal host and runs one keyed `IWorkerJob`. The host has the service defaults and no processors or relays. The job's result is the process exit code, and an unknown job exits 2.
- **`smoke-test`** checks two things:
  - `/health/ready` returns 200;
  - `Smoke:ProtectedPath` returns 401 without a token (skipped with a warning when empty).

  Its typed client allows 30-second attempts, 6 retries and 3 minutes in total, because dev's API scales to zero.
- **AppHost:**
  - locally, `smoke-test` is an explicit-start resource referencing the API;
  - in Azure, it's a scheduled job every 5 minutes (UTC) with its own identity, `ReplicaTimeout` 600 and no retries. `Smoke__ApiBaseAddress` is `http://<api>`, the in-environment name, because the external FQDN goes through dev's IP allow list (S16).
- **A system test** starts `smoke-test` against the whole local AppHost and expects exit code 0.

### Workflows (`--ci github`)
- **`ci.yml`** runs on pull requests and on pushes to `main`. The build job restores in locked mode. Four parallel jobs follow it:
  - **fast**: unit, architecture and contract tests, then the scripts build;
  - **integration** (Docker);
  - **system** (Docker);
  - **infra**: `aspire publish` for dev and prod, PSRule for each, and the SARIF upload.

  `.github/scripts/test.sh` runs each test project with Cobertura coverage. `coverage-summary.sh` writes a ReportGenerator `MarkdownSummaryGithub` to the job summary (reported, not gated). For pull requests, the base branch's `contracts/` becomes `CONTRACTS_BASELINE`.
- **`deploy.yml`** runs on pushes to `main` and on manual dispatch. It deploys dev, then prod, through the reusable `deploy-environment.yml`:
  1. log in with OIDC (`azure/login`, variables only);
  2. `bootstrap.cs --check-roles`;
  3. `aspire deploy --non-interactive`, with one retry after 60 seconds;
  4. start `smoke-test` and poll the execution until it ends.

  Concurrency never cancels a deploy in progress.
- **`codeql.yml`**: C#, manual build, on pull requests, on pushes to `main` and weekly. It needs `actions: read` in a private repository.
- **`.github/dependabot.yml`**: `nuget`, `github-actions` and `dotnet-sdk`, weekly, with a 14-day `cooldown` and grouped minor and patch updates.
- **Action pins**, all past the two-week rule:
  - `actions/checkout` 7.0.1;
  - `actions/setup-dotnet` 6.1.0 (it reads `global.json`);
  - `azure/login` 3.1.0;
  - `github/codeql-action` 4.39.3.

  The tools manifest adds ReportGenerator 5.6.0.

### Scripts
- `bootstrap.cs --check-roles` reads the roles from `aspire publish`, then the deploy identity's conditioned RBAC Administrator assignment. It fails, naming the role, when the AppHost grants one outside the condition. This settles the phase 4 deferral.
- `teardown.cs` waits up to 60 minutes for a Container Apps environment to go (S16 saw 29 minutes).

## Findings

- **`dotnet tool restore` with several tools and an empty tool cache misattributes commands** ([dotnet/sdk#53783](https://github.com/dotnet/sdk/issues/53783), all SDKs, untriaged). It failed on every fresh runner once the manifest had three tools, and `--disable-parallel` didn't help. The workflows retry once (the issue's workaround), and the generated README tells people to rerun.
- **`HostCapture` content root.** Every host's `appsettings*.json` is copied to the test output folder, where one file of each name survives, depending on build order. Phase 4's per-host Dev/Prod startup tests could validate the wrong host's files. `HostCapture` now passes `--contentRoot` with the host's project folder, as `WebApplicationFactory` does for web hosts. The smoke-job startup test exposed it: it passed in the template and failed in the generated solution.
- **PSRule 2.9.** A `SuppressionGroup` without `if` crashes the run (null reference). `ruleSuppressed: Warn` prints one line per suppressed rule and resource (1,613), so it's `Ignore`.
- **Code scanning on a private repository** needs GitHub Code Security. CodeQL fails at the upload. PSRule's upload steps continue on error, and the PSRule steps are the gate.
- **Concurrent local builds deadlock.** A `verify-template.sh` build and a test build running at once hung for an hour in MSBuild and the compiler server, at a load average of 49. Run verification on its own.

## Verification

- **Local:**
  - `eng/verify-template.sh` passed all six cases on a disk-backed work folder (`/tmp` is a 3.9 GB tmpfs, too small for six solutions):
    - zero warnings in every case;
    - 129 tests in the default, no-workflows, no-CI and skip-restore cases, 59 in no-sample and minimal;
    - all three scripts built in every case, and every `--what-if` passed (7 roles).

    That is 117 + 12 since phase 4: 9 contract tests, the smoke-test system test, and two smoke-job startup tests.
  - The smoke-test system test passes against the full local AppHost.
  - `eng/negative-checks.sh` checks 15 (OpenAPI drift) and 16 (a breaking event change, which the snapshot update also refuses) fail as expected.
- **S14:** PSRule run locally and on GitHub. Locally: dev 469 rules, prod 493 rules. On the runner, with the smoke-test module: dev 488 over 89 resources, prod 512 over 94. 0 failures in each. A removed NSG deny rule fails the gate.
- **S16:** run in Azure (`rg-spike-16`). [Result](../spikes/results/S16-smoke-job.md).
- **Scratch repository** (`MarcelMichau/boring-ci-check`, private, approved; generated with `dotnet new boring -n Acme.Shop`):
  - CI on `main`: all five jobs green once the tool-restore retry and the `HostCapture` fix were in. Before that:
    - the restore bug failed every job on a fresh runner;
    - the fast job then failed on the collision alone.
  - CI on a pull request: all five jobs green. `CONTRACTS_BASELINE` came from `main`'s `contracts/`. The pull request was closed unmerged.
  - CodeQL: the analysis completes, then the upload stops on "Code scanning is not enabled".
  - Deploy runs were cancelled: the scratch repository has no Azure environment. A real deploy belongs to the phase 8 end-to-end run.
  - Dependabot: the NuGet update job ran and opened no pull requests, because everything is current within the 14-day cooldown.
- actionlint 1.7.12 is clean on the generated workflows.

## Deferred

| Work | Dependency |
| --- | --- |
| A real deploy through `deploy.yml`: OIDC, `--check-roles`, the retry and the post-deploy smoke test against Azure | Phase 8 end-to-end run |
| Whether Dependabot updates the per-project lock files, the scripts' lock files and `.config/dotnet-tools.json` (it opened no update to look at) | When an update appears (phase 8, or the scratch repository later) |
| Alert on a failed smoke-test execution (alert #1) and the other monitoring suppressions in `Starter.Phase6.Monitoring` | S12, phase 6 |
| Template CI running PSRule and actionlint over each switch combination | Phase 7 |
