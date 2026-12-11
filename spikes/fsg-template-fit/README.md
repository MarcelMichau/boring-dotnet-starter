# FSG domain portability probe

This is a throwaway local experiment accompanying the [comparison](../../docs/research/fake-survey-generator-comparison.md), outside the numbered Azure spike sequence. It tests whether the survey calculation domain can compile and run in a generated boring module. It is not a working replacement application.

The follow-up [HTTP/SQL slice](../../docs/research/fsg-http-slice.md) wires registration, create/read/list, owner checks, conditional deletion, audit and outbox persistence into generated output. All 80 cases passed on native x64 (12 unit, 45 architecture, 14 real-SQL integration, 9 contract), with zero build warnings/errors and no source fixes. Run it with `bash spikes/fsg-template-fit/run.sh /absolute/path/to/pinned-fsg-checkout http`. The default `domain` mode remains the original compilation probe below; HTTP mode additionally requires Docker with working SQL Server AMD64 execution support. On the local ARM64 host, QEMU executes simple binaries but SQL Server segfaults; the native x64 run is the SQL evidence. Neither mode deploys to Azure.

The follow-up [React and analysis slice](../../docs/research/fsg-ui-and-analysis.md) adds `ui` for Chromium and the scaffolded analysis endpoint with local fixtures, and `ui-sql` for the same workflow against disposable SQL Server. Both use a deterministic SystemOne fixture and a development-only test identity.

The [template refresh](../../docs/research/fsg-template-refresh.md) compares the original baseline with the newer starter and documents how to run against a specific template revision.

## Reproduce

Prerequisites: this repo's .NET SDK, Git, Bash and Python 3. No Docker, Azure resources, Auth0 login or Foundry access is needed. Obtain a clean checkout of [FSG at d29f50a](https://github.com/MarcelMichau/fake-survey-generator/tree/d29f50a03cf8a9e01aab4528fb15184069ba5d77), then run from this repository:

```bash
bash spikes/fsg-template-fit/run.sh /absolute/path/to/pinned-fsg-checkout
```

The runner makes a new temporary output directory, prints its path, packs and installs the template into an isolated template hive, creates `SurveyFit`, adds/registers Surveys, imports the domain, builds and runs the module and architecture tests. Output is retained for inspection. It does not alter the FSG checkout or global template registrations. No cloud resources are created. `--sample-module false --workflows false --ci none` reflects the bounded probe, not a recommendation to remove CI from the eventual application.

`import-domain.py` imports 16 domain/support files and retains the FSG MIT licence and source/import SHA-256 hashes in `Imported/manifest.json`. Adaptations are explicit:

- Relocate namespaces, make top-level implementation types internal and remove JetBrains usage annotations.
- Replace `NonEmptyString`'s third-party value-object base with a native record retaining its constructor, value property and conversions. Test equality and whitespace rejection. This is not proof of every serialization/formatting behavior of the old base.
- Pass an explicit creation timestamp through Survey to SurveyCreatedDomainEvent. The eventual handler would obtain this from its injected TimeProvider.

The three vote distribution algorithms and their selection/reset logic are retained. No third-party application package is added. Exception-based domain failures and the original entity/event infrastructure remain; a full template-conforming port must adapt those to the starter's unions, aggregate/audit and event conventions.

## Observed result: 2026-12-04

Template baseline: `2d46c6985cf9c7869eecc418101c95392c42f837`. FSG baseline: `d29f50a03cf8a9e01aab4528fb15184069ba5d77`. SDK: 11.0.100; MSTest SDK: 4.5.3; Linux arm64.

The runner's pack/scaffold/import/build/test sequence was executed locally as individual commands, using `/tmp/boring-fsg-fit-20261204` as its output directory. The checked-in runner reproduces that sequence with a fresh temporary directory.

| Check | Result |
| --- | --- |
| Pack/install main template and scaffold empty solution | Passed |
| Install/scaffold Surveys and register catalog entry | Passed |
| Build complete generated solution, warnings as errors | Passed; 0 warnings, 0 errors |
| Surveys module tests | 12 passed: 10 imported-domain behavior cases, 2 scaffolded permission tests |
| Generated architecture tests | 45 passed |
| Shell syntax and research source/local links | Passed |

The first domain build failed on RS0030 for `DateTimeOffset.Now`; the timestamp adaptation resolves it. A subsequent build caught CA1861 in the added test; its expected array was made static. No analyzer or architecture rule was suppressed. An initial local MSBuild-server run exited without diagnostics; subsequent builds used `--disable-build-servers`.

Local evidence: [generated solution](/tmp/boring-fsg-fit-20261204/app/SurveyFit.slnx), [build log](/tmp/boring-fsg-fit-20261204/build.log), [module test log](/tmp/boring-fsg-fit-20261204/domain-tests.log), [architecture test log](/tmp/boring-fsg-fit-20261204/architecture-tests.log). These temporary files are not committed artifacts.

The ten domain cases cover million-respondent vote conservation/reset, fixed votes with unassigned remainder, one-sided reset, case/whitespace duplicate rejection, negative/excess individual preferred votes, excess combined preferred votes, empty options, creation event/owner/timestamp and native value equality/validation. They are characterization cases drawn from FSG behavior, not its entire original test suite or a statistical/performance benchmark.

**Not proved:** EF mapping/data migration, registration/ownership enforcement through HTTP, template audit/outbox participation, notification delivery, idempotency/ETags, Foundry integration, UI compatibility, Azure deployment or production readiness. Architecture checks passing do not prove the imported entities use template auditing: the audit-root check recognizes subclasses of the template's AggregateRoot, and the imported legacy base is not one. The comparison describes the next end-to-end slice and compatibility decisions.
