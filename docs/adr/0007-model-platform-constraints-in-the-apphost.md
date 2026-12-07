# Model platform constraints in the AppHost

Azure and the emulators use one declared topology. KEDA reads Service Bus backlog using the Worker identity. Durable Task uses the Aspire emulator locally and Bicep in Azure. The Data Contributor role is needed because the narrower Worker role cannot schedule orchestrations.

Dev and prod use non-overlapping networks so they can be peered. Decide the Container Apps subnet size before provisioning. Private endpoint subnets need no egress. Compute and the deployment script require egress to Azure services. Dev App Configuration has Entra-only public access for operators, so public access must be restored after adding the private endpoint.

Resource audit diagnostics are declared next to the resource so PSRule and deployment can associate them. SQL auditing uses the master database’s diagnostic settings. Alert query validation is deferred because a new workspace may lack tables until telemetry arrives. Health probes suppress instrumentation for the entire endpoint so dependency spans cannot escape as orphan traces. Logs are collected independently of trace sampling.

See [environment design](../design/design-environments.md), [observability design](../design/design-observability.md), and [infrastructure verification](../spikes/results/S14-psrule.md).
