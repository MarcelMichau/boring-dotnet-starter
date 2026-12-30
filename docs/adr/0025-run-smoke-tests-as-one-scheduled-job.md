# 0025. Run smoke tests as one scheduled job inside the environment

- **Status:** Accepted
- **Date:** 2026-12-03
- **Related:** [Environments: CI/CD](../reference/deployment.md#cicd-github-actions), [Observability: alerts](../reference/alerts.md), [ADR 0003](0003-separate-azure-provisioning-from-runtime-access.md), [ADR 0034](0034-run-the-smoke-test-as-a-pipeline-step.md) (changes what starts the job after a deploy)

## Context

After each deploy, and every 5 minutes, a smoke test checks that the API is healthy and rejects anonymous calls. Prod's API is internal, so the test must run inside the environment.

## Decision

- Use one Container Apps Job, `smoke-test`, built from the Worker image in job mode. It is published with `PublishAsScheduledAzureContainerAppJob("*/5 * * * *")`.
- The deploy workflow starts the same job with `az containerapp job start` and waits for the execution's result. There is no separate manual-trigger job.
- The job calls the API at `http://<api>`, its in-environment app name, which the AppHost sets in Azure.
- It checks `/health/ready` and expects 401 on a protected path, taken from the Worker setting `Smoke:ProtectedPath`. With no module, the 401 check is skipped with a warning.
- A failed execution raises an alert.

## Alternatives considered

- **Two job resources** from the same project, one scheduled and one manual. Not needed, because a scheduled job can be started on demand.
- **Calling the environment FQDN**, which Aspire's service reference writes for an external endpoint. Dev's ingress IP allow list blocks it even from inside the environment, and adding the Container Apps subnet to the list doesn't help.

## Consequences

- Dev's IP allow list stays exactly the developers' addresses.
- A smoke test every 5 minutes keeps one dev API replica warm. That cost is small but not zero. A less frequent schedule would delay the alert.
- Aspire builds one image per resource, so the registry holds `worker` and `smoke-test` images with the same content.
- `az containerapp job logs show` loses output once the replica has gone. Use Log Analytics (`ContainerAppConsoleLogs_CL`).

## Evidence

Spike S16 (2026-12-03), on Aspire 17.0.0 with dev's network shape. The job ran on schedule, and a manual start of the scheduled job reached a final status within 40 seconds. FQDN calls got `403 RBAC: access denied`. App-name calls passed both checks, arriving from the environment's internal proxy. The end-to-end Azure verification on 2026-12-08 passed the post-deploy and scheduled smoke tests in dev and prod.

The spike code was in `spikes/S16-smoke-job` up to commit `2129602`.
