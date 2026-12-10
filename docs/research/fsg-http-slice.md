# FSG: the first HTTP and SQL slice

Date: 2026-12-04. Follow-up to the [comparison](fake-survey-generator-comparison.md) and [domain portability probe](../../spikes/fsg-template-fit/README.md). This experiment changes generated output, not the template's implementation or settled design.

## What the slice exercises

The generated `SurveyFit` application now exposes authenticated, versioned endpoints for registering a user, creating a survey, reading it, listing the current user's surveys and deleting with `If-Match`. It retains the imported FSG Survey/User/options and vote strategies, including fixed distributions with unassigned votes and the million-respondent creation limit.

The import adapter changes the former `AuditableEntity` to derive from the template's `AggregateRoot`, keeps integer IDs and passes an explicit timestamp into survey creation. EF maps native-record `NonEmptyString` values through a converter, maps options with `OwnsMany` and a backing field, and enforces a unique external subject. SQL HiLo assigns IDs before SaveChanges, allowing the domain-event handler to put the real survey ID in a scalar versioned `SurveyCreatedV1` outbox event. The module's existing interceptor handles domain-event dispatch, audit and database writes in the same save. Wording and profile fields are classified as personal data for audit redaction.

The adapter still retains FSG's exception-based domain guard methods. Handlers map those expected failures into template union outcomes. A production port would decide whether to change the domain method signatures to unions too; this experiment does not silently rewrite the algorithms to satisfy that convention.

## Explicit experiment choices

- Authentication uses the starter's real JWT validation with locally minted test tokens. External ID and Auth0 configuration/user migration are outside this slice.
- Registration takes display name/email as validated request input **for this test application only**. The subject always comes from the authenticated actor. This does not verify an email or reproduce FSG's trusted provider-profile lookup.
- Only delegated users can register or use their surveys. Permission scopes are necessary but do not bypass registration/ownership checks. Reads, lists and deletes are filtered by the registered owner; another user's survey reads/deletes as 404. FSG's existing delete endpoint returns 403 for another owner, so the privacy-preserving 404 here is an explicit contract difference.
- Routes use `/v1/surveys`, `/v1/surveys/user` and `/v1/surveys/registration`. All POSTs require an idempotency key under the starter convention. Registration with a new key for the same subject returns the same user; a unique SQL index arbitrates concurrent requests.
- No shared read cache is introduced in this first slice; cache-hit ownership and cross-replica invalidation remain for the later UI/cache stage.
- No Worker, Service Bus emulator or external notification runs in this slice. Outbox persistence is in scope; transport delivery is not. Analysis/Foundry and browser integration remain separate work.
- No Azure resources are created or billing/subscription settings changed.

## Reproduce

```bash
bash spikes/fsg-template-fit/run.sh /absolute/path/to/clean-pinned-fsg-checkout http
```

The source checkout must be at `d29f50a03cf8a9e01aab4528fb15184069ba5d77`. The runner creates fresh temporary output, uses isolated template registrations, imports and wires the domain, restores the pinned tools, generates an `AddSurveyDomain` migration, builds and runs the relevant tests. Contract snapshots are accepted only inside that new generated experiment. The base template and original FSG checkout are untouched.

The source overlays are in [slice](../../spikes/fsg-template-fit/slice); [wire-slice.py](../../spikes/fsg-template-fit/wire-slice.py) makes the import and module-registration adaptations. The generated migration creates `surveys.Users`, `surveys.Surveys`, `surveys.SurveyOptions`, two integer-ID sequences, an ownership FK, a unique external-subject index and SQL rowversion columns. Platform and module migrations are applied by the existing Aspire-backed integration fixture against real SQL Server.

HTTP mode requires a Docker host that can execute the SQL Server `linux/amd64` image. A minimal preflight runs `/bin/true` inside that image; this catches missing execution support without starting a database or substituting EF InMemory.

## Verification and findings

**The complete slice passed native x64 verification without fixes: 80 cases passed, none failed or skipped, and the generated solution built with zero warnings/errors.** Results: 12 module unit cases, 45 architecture cases, 14 real-SQL integration cases and 9 contract cases. All SQL assertions actually ran against SQL Server 2022 CU28 (`16.0.4325.4`), with EF applying the platform/initial module migrations followed by `20261204081500_AddSurveyDomain`.

The user-authorized [native x64 verification thread](t3-thread://v2/f9915cdb-40e2-414c-9ff1-1835d0afdb16/mcp:launch:4ad7a96dd6dc3d7b6beff3da7fae5f622c1af3d8a85e244e98f657b07e21745f) ran `bash spikes/fsg-template-fit/run.sh /home/marcel/github/fake-survey-generator http` on `agent-sandbox`. It confirmed the exact template baseline (`2d46c6985cf9c7869eecc418101c95392c42f837`), clean pinned FSG input, and experiment files byte-identical to the transferred archive. Remote generated output and the complete run log are retained at `/tmp/boring-fsg-fit.rLjrwYx3` and `/tmp/boring-fsg-fit.rLjrwYx3/run.log` on that machine. The disposable SQL container was removed; no experiment containers remain there.

Local ARM64 verification independently passed the build, 12 module unit cases, 45 architecture cases and 9 contract cases. Contract tests were rerun locally without snapshot-update mode after accepting the new API/event schemas. Local SQL runs aborted in assembly setup before any assertion ran; those aborts are environment failures, distinct from the successful native x64 application verification below.

Two practical template-fit findings surfaced:

1. The existing generic authorization matrix assumes any matching scope/app role grants access and fabricates GUID route values. A user-owned application with integer IDs, registration prerequisites and user-only operations cannot use that assumption unchanged. The experiment keeps the generic matrix for the audit endpoint and uses focused tests for survey resource authorization. No template helper was modified.
2. EF Core 11 reports `ExecuteSqlInterpolatedAsync` as obsolete and directs callers to `ExecuteSqlAsync`. The concurrent-change test uses the current API. [Current API reference](https://learn.microsoft.com/en-us/dotnet/api/microsoft.entityframeworkcore.relationaldatabasefacadeextensions.executesqlasync). The mappings use documented [value conversion](https://learn.microsoft.com/en-us/ef/core/modeling/value-conversions) and [owned collection](https://learn.microsoft.com/en-us/ef/core/modeling/owned-entities#collections-of-owned-types) capabilities; no custom persistence framework was added. The current docs also suggest considering complex types for value semantics; this experiment retains FSG/template owned-collection mappings to keep the scope narrow.

The SQL test assembly contains eight new cases plus six scaffolded audit/authorization cases. The new cases cover the complete lifecycle and saved audit/outbox evidence; another registered user's denial; repeated/concurrent registration; unregistered caller denial; scope versus domain authorization; create replay without another outbox event; missing/malformed/actually stale SQL rowversions on deletion; and validation/domain failures without survey/audit/outbox writes. They do not yet inject a failure between SQL statements to prove transaction rollback or test post-commit response-loss windows in the starter's separate idempotency store.

## ARM64 workstation setup

The first SQL run aborted in assembly setup before executing assertions: the SQL Server image is AMD64 and this ARM64 workstation had no registered emulator. A minimized repro, `docker run --rm --network none --platform linux/amd64 --entrypoint /bin/true mcr.microsoft.com/mssql/server:2022-latest`, also failed with `exec format error`.

The user explicitly authorized enabling AMD64 emulation. Docker's [documented QEMU/binfmt approach](https://docs.docker.com/build/building/multi-platform/#install-qemu-manually) was used, scoped to AMD64. This NixOS host first needed `binfmt_misc` mounted in the host mount namespace; an installer mounting it only inside its own container reported success without making subsequent containers work. Docker also rejected a direct bind mount into `/proc`, so the host filesystem was bound to `/host-binfmt` and the installer's documented `--mount` flag selected it.

The resulting `qemu-x86_64` registration is enabled with `POCF` flags, including the required `F`, and the original `/bin/true` repro passes. This is runtime host setup, not a persistent NixOS configuration change; a reboot may require re-enabling it. The installer containers remove themselves. No template script automatically changes host emulation settings.

However, SQL Server 2022 itself then exits with code 139 (segmentation fault). A standalone container with no application, ports or volume reproduces the crash, as does a single-variable counterfactual with `QEMU_CPU=max`. The failed Aspire fixture is therefore not evidence of a domain/mapping defect. Both diagnostic containers and their temporary credential file were removed. Emulation remains enabled as requested by the user. The user subsequently authorized transferring the experiment to linked native-x64 `agent-sandbox`; all 14 SQL integration cases passed there without changes to the experiment source. Local SQL Server under QEMU remains unusable despite the successful native run.

## Remaining work

The API/database slice is verified. The next stage is attaching the existing React UI and analysis adapter. That stage must deliberately reconcile routes, registration profile sourcing, response DTOs, idempotency keys, ETags, cache/session behavior and analysis timeouts. It should not wait on, or implicitly adopt, the separate FSG External ID provisioning experiment.
