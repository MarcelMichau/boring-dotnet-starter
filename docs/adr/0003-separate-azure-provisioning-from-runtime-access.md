# Separate Azure provisioning from runtime access

Bootstrap uses the subscription tenant from the ARM challenge because the CLI tenant can differ. It registers subscription-level providers before granting resource-group access. A condition derived from the published infrastructure limits what the deploy identity can assign. Stable assignment IDs and bounded replication retries allow reruns. Custom GitHub OIDC subjects must be supplied explicitly when repository metadata cannot determine them.

Every Azure process gets its own identity. SQL connection strings bind in the Container Apps template after Aspire’s default role inference, which would otherwise grant db_owner. MigrationService assigns each principal one database role because SQL DENY overrides grants from other roles. The SQL deployment script mounts its transient file share by key, so the storage account needs shared-key access while anonymous blob access is disabled.

Deployment gates app rollout on a successful migration job and skips caching Aspire state because it can hold prompted values. An initial deployment can retry after Entra replication lag because provisioning is idempotent. The smoke job uses the app name because dev’s ingress allow list also blocks internal calls to the public FQDN. Its timeouts accommodate cold replicas.

Teardown purges registrations by unique name because resource group deletion cannot free those names. It deletes the Container Apps environment directly and waits for it to release the VNet. Resource group deletion alone can leave the environment in ScheduledForDelete.

See [environment design](../design/design-environments.md), [S03](../spikes/results/S03-deploy-identity.md), [S05](../spikes/results/S05-migrations.md), and [S16](../spikes/results/S16-smoke-job.md).
