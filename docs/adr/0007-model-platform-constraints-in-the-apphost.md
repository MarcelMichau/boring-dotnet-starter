# 0007. Model platform constraints in the AppHost

- **Status:** Accepted
- **Date:** 2026-12-07
- **Related:** [Environments](../architecture/environments.md), [Observability](../architecture/observability.md), [ADR 0011](0011-declare-the-network-in-the-apphost.md), [ADR 0019](0019-scale-the-worker-with-keda-and-managed-identity.md), [ADR 0021](0021-entra-only-telemetry-ingestion-with-unsampled-logs.md), [ADR 0022](0022-run-workflows-on-durable-task-scheduler.md)

## Context

The AppHost is the single description of local and Azure infrastructure. Platform limits and quirks belong there, where the build and the deploy apply them, not in runbooks.

## Decision

**Topology.**
- Azure and the emulators use one declared topology.
- KEDA reads the Service Bus backlog with the Worker's identity.
- Durable Task uses the Aspire emulator locally and Bicep in Azure. The Worker needs the Data Contributor role, because the narrower Worker role can't schedule orchestrations.

**Network.**
- Dev and prod use non-overlapping address spaces, so they can be peered.
- Decide the Container Apps subnet size before provisioning; it can't change later.
- Private endpoint subnets need no egress. Compute and the deployment script need egress to Azure services.
- Dev's App Configuration keeps Entra-only public access for operators, so public access must be restored after the private endpoint is added.

**Diagnostics.**
- Resource audit diagnostics are declared next to their resource, so PSRule and the deploy can associate them.
- SQL auditing uses the master database's diagnostic settings.
- Alert query validation is deferred, because a new workspace may lack tables until telemetry arrives.
- Health probes suppress instrumentation for the entire endpoint, so dependency spans can't escape as orphan traces.
- Logs are collected independently of trace sampling.

## Consequences

- A new platform constraint becomes an AppHost change, checked by PSRule and by the template's verification.
