# 0034. Run the smoke test as a deploy pipeline step

- **Status:** Accepted
- **Date:** 2026-12-30
- **Related:** [Azure deployment](../reference/deployment.md), [ADR 0014](0014-run-migrations-as-a-job-before-rollout.md), [ADR 0025](0025-run-smoke-tests-as-one-scheduled-job.md)

## Context

The deploy workflow started the `smoke-test` job with the Azure CLI and polled it in Bash. Only GitHub Actions deploys got that check. The AppHost already starts and polls the migration job in a pipeline step.

## Decision

Add a `run-smoke-test` pipeline step that depends on the API, the Worker and the smoke-test job being provisioned, and is required by `deploy`. It shares its start-and-poll code with `run-migrations`, in `Infrastructure/DeployJobs.cs`. The workflow only runs `aspire deploy`.

This replaces only how [ADR 0025](0025-run-smoke-tests-as-one-scheduled-job.md) starts the job after a deploy. The job, its checks and its schedule are unchanged.

## Alternatives considered

- **Keep the workflow step.** It works, but each CI system needs its own copy, and a local deploy skips the check.

## Consequences

- Every `aspire deploy` ends with a smoke test, whether it runs in GitHub Actions, another CI system or locally.
- A failed smoke test fails the deploy, but the new revisions are already serving. The error says so and names the log table.
- In GitHub Actions a failure also triggers the workflow's one retry of `aspire deploy`, which runs the migrations and the smoke test again.

## Evidence

On Azure on 2026-12-30 with Aspire 17.0.2, the step passed in 42 seconds after an upgrade. With a deliberately wrong API address, the job failed, the step reported it and `aspire deploy` exited with a non-zero code.
