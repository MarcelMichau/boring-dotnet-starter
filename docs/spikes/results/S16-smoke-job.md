# S16 — Smoke-test job: schedule + manual trigger

- **Date**: 2026-12-03
- **Outcome**: pass, with one finding that shapes the implementation. One scheduled job serves both triggers. The smoke test must call the API by its in-environment app name, because dev's ingress IP allow list blocks the environment FQDN even from inside the environment.
- **Versions**: .NET SDK 11.0.100, Aspire 17.0.0, Azure CLI with the `containerapp` extension. Region `southafricanorth`, resource group `rg-spike-16` (approved).

## What was tested

[spikes/S16-smoke-job](../../../spikes/S16-smoke-job/) mirrors dev's network shape:
- a VNet-integrated, external, workload-profiles Container Apps environment;
- an `api` app with external ingress and an IP allow list (`203.0.113.10/32`) that excludes the environment's own addresses;
- a `worker` app;
- `smoke-test`, built from the same Worker project, started with `job smoke-test` arguments, and published with `PublishAsScheduledAzureContainerAppJob("*/5 * * * *")` and a reference to the API.

`aspire deploy` deployed it in about 8 minutes.

## Evidence

- **Schedule.** Container Apps ran `smoke-test` at 08:00 and 08:05 UTC. Scheduled executions get numeric names (`smoke-test-29938080`).
- **Manual start of the scheduled job.** `az containerapp job start -n smoke-test` started an execution (`smoke-test-c16vahr`) of the Schedule-triggered job. Polling `az containerapp job execution show` reached a final status within 40 seconds. No second, manual-trigger job is needed.
- **The API reference.** Aspire wrote `services__api__http__0=https://api.<environment domain>`, the environment FQDN, because the API's endpoint is external.
- **IP allow list.**
  - Calls to that FQDN from the job got `403 RBAC: access denied` on every path. Calls from a laptop got 403 too, as intended.
  - Adding the Container Apps subnet (`10.16.0.0/23`) to the allow list didn't help: FQDN calls don't arrive from the subnet's addresses.
  - With `services__api__http__0=http://api` (the app name inside the environment) and the allow list back to the documentation range alone, the checks passed: `/health/ready` 200, the protected path 401. The API saw the caller as `100.100.0.52`, the environment's internal proxy. In-environment app-name calls skip the ingress IP rules.
- **Images.** Aspire builds and pushes one image per resource, so the same project gave `worker` and `smoke-test` repositories in the registry. The builds ran in parallel and took about 10 seconds. The content is the same; the digests differ.
- **Logs.** `az containerapp job logs show` lost an execution's console output once the replica had gone. Log Analytics (`ContainerAppConsoleLogs_CL`) kept it.
- **Teardown.**
  - The apps and job deleted in seconds.
  - The VNet-integrated environment took about 29 minutes from the first direct delete to gone, mostly in `ScheduledForDelete`. One CLI delete stopped polling, and repeated direct deletes every 30 seconds saw it through.
  - `teardown.cs`'s 30-minute limit was too close, so it is now 60 minutes.

## Surprises / differences from the design docs

- `design-solution-layout.md` lists a manual-trigger job for "the post-deploy `smoke-test` run" next to the scheduled one. One scheduled job does both.
- The design's smoke test calls "the API". In dev it must use the in-environment name (`http://<api>`): the environment FQDN goes through the IP allow list.
- Dev's API scales to zero, and a smoke test every 5 minutes is more often than Container Apps' default scale-down. In practice dev keeps one API replica warm. The cost is small on Consumption, but it isn't zero.
- The design says the smoke test checks "a protected endpoint". With `--sample-module false` the API maps no versioned endpoint, so nothing returns 401.

## Proposed design changes (approved 2026-12-03, applied)

1. `design-solution-layout.md` ("Jobs") and `design-environments.md`: one scheduled `smoke-test` job. The deploy workflow starts it with `az containerapp job start` and waits for the execution's result. There is no separate manual job.
2. `design-environments.md`: the smoke test calls the API at `http://<api>`, its in-environment app name, set by the AppHost in Azure. Dev's IP allow list stays exactly the developers' addresses.
3. `design-environments.md` / `design-observability.md`: the protected path is a Worker setting (`Smoke:ProtectedPath`, one of a module's GET endpoints). With no module the 401 check is skipped with a warning.
4. Note in the dev cost section that the 5-minute smoke test keeps dev's API warm. If that matters, dev's schedule could be less frequent; the alert would then fire later.

## Cleanup done

- Deleted the apps and the job, then the environment directly (repeated until gone at 08:38 UTC), then `rg-spike-16`.
- A subscription query confirmed that `rg-spike-16` is gone (see the phase 5 build note).
