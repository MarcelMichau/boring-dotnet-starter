# 0003. Separate Azure provisioning from runtime access

- **Status:** Accepted
- **Date:** 2026-12-07
- **Related:** [Environments](../concepts/azure.md), [ADR 0012](0012-deploy-as-a-managed-identity-with-oidc.md), [ADR 0014](0014-run-migrations-as-a-job-before-rollout.md), [ADR 0025](0025-run-smoke-tests-as-one-scheduled-job.md), [ADR 0033](0033-make-the-migrations-identity-the-sql-administrator.md) (replaces the SQL owner grant and deployment script)

## Context

One identity provisions an environment and others use it at runtime. Each should hold only the access its job needs, and bootstrap, deploy and teardown must be safe to rerun.

## Decision

**Bootstrap.**

- Bootstrap uses the subscription's tenant from the ARM challenge, because the CLI's tenant can differ.
- It registers subscription-level resource providers before granting resource-group access.
- A condition derived from the published infrastructure limits what the deploy identity can assign.
- Stable assignment IDs and bounded replication retries make reruns safe.
- Custom GitHub OIDC subjects must be supplied explicitly when repository metadata can't determine them.

**Runtime identities.**

- Every Azure process gets its own identity.
- SQL connection strings bind in the Container Apps template after Aspire's default role inference, which would otherwise grant `db_owner`. A publish check in template verification fails on any unexpected SQL owner grant.
- MigrationService assigns each principal one database role, because a SQL `DENY` overrides grants from other roles.
- The SQL deployment script mounts its transient file share by key. The storage account therefore needs shared-key access, while anonymous blob access is disabled.

**Deploy.**

- App rollout is gated on a successful migration job.
- Aspire state isn't cached, because it can hold prompted values.
- An initial deployment can retry after Entra replication lag, because provisioning is idempotent.
- The smoke job calls the API by its app name, because dev's ingress allow list also blocks internal calls to the public FQDN. Its timeouts allow for cold replicas.

**Teardown.**

- Teardown purges app registrations by unique name, because resource group deletion can't free those names.
- It deletes the Container Apps environment directly and waits for it to release the VNet. Resource group deletion alone can leave the environment in `ScheduledForDelete`.
- It purges Key Vaults without purge protection and reports protected ones with the date their names become free.

## Consequences

- Adding a role to the AppHost means rerunning bootstrap before the next deploy.
- Prod's Key Vault and App Configuration names stay reserved after teardown until their soft-delete retention ends.
