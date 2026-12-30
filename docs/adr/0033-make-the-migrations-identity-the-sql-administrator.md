# 0033. Make the migrations identity the SQL administrator

- **Status:** Accepted
- **Date:** 2026-12-30
- **Related:** [Azure infrastructure](../concepts/azure.md), [ADR 0003](0003-separate-azure-provisioning-from-runtime-access.md), [ADR 0011](0011-declare-the-network-in-the-apphost.md), [ADR 0014](0014-run-migrations-as-a-job-before-rollout.md)

## Context

The MigrationService changes the schema and gives every other identity its database role, so its identity needs full control of the database. Aspire grants that with a deployment script that runs as a separate SQL administrator identity.

SQL is private, so the script had to run inside the VNet. It brought a second identity, a storage account with shared-key access, a `file` private endpoint with its own DNS zone, and a delegated subnet with an NSG. Aspire would also grant `db_owner` to every app that references the database, so the AppHost had to add runtime connection strings in a way Aspire doesn't see.

## Decision

- Make the migrations identity the SQL server's Entra administrator, in place of the identity Aspire creates. Entra-only authentication stays on.
- Clear Aspire's default role assignments on the server, so it generates no deployment script and grants no database role. Apps and jobs use an ordinary `WithReference(database)`.
- The MigrationService still gives each app and job identity one database role.
- Template verification fails if the published output contains `db_owner`, or if the administrator isn't the migrations identity.

This replaces the parts of [ADR 0003](0003-separate-azure-provisioning-from-runtime-access.md) and [ADR 0011](0011-declare-the-network-in-the-apphost.md) about the SQL owner grant, the deployment script and the `deployment-scripts` subnet.

## Alternatives considered

- **Keep Aspire's deployment script.** It limits the migrations identity to one database, but costs the resources above and a workaround in every app and job.
- **An Entra group as administrator.** People could be added for support access, but the deploy identity would need broader Microsoft Graph rights to manage it.

## Consequences

- The migrations identity controls the whole logical server, not just one database. The server hosts only this application's database, and only the migration job uses the identity.
- A server has one Entra administrator. To give people access, use an Entra group that contains them and the migrations identity.
- A solution that adds a second database to the server gives the migrations identity control of that one too.
- Environments deployed earlier keep the unused resources, because a deploy doesn't delete what the AppHost no longer declares. The changelog lists them.

## Evidence

Verified on Azure on 2026-12-30 with Aspire 17.0.2, in dev's shape:

- **Upgrade.** An environment deployed with the deployment script was upgraded in place. The administrator changed to the migrations identity, although the [ARM reference](https://learn.microsoft.com/en-us/azure/templates/microsoft.sql/servers) says `administrators` applies only when a server is created. After the unused resources were deleted, the migration, housekeeping and smoke-test jobs still succeeded.
- **New environment.** A deploy into an empty resource group succeeded on the first attempt. Migrations created the schema, and every job that uses the database succeeded with its own role.
- **Size.** The upgraded resource group went from 69 resources to 61.

Prod's shape was published and passes PSRule, but wasn't deployed.
