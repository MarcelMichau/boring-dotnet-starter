# 0020. Zone redundancy in prod, and Durable Task Scheduler on Consumption

- **Status:** Accepted
- **Date:** 2026-12-03
- **Related:** [Environments: sizing](../reference/environments.md#what-differs-in-sizing)

## Context

Prod runs in a single region with availability zones. Each zone-redundant resource should be configured from the AppHost, and the cost of each prod SKU should buy availability.

## Decision

- In prod, the AppHost sets zone redundancy on:
  - the Container Apps environment (`IsZoneRedundant`, workload profiles, VNet-integrated);
  - Azure SQL General Purpose, provisioned (`IsZoneRedundant`).
- Service Bus Premium is zone-redundant by default in a region with zones, so the AppHost sets nothing for it.
- Durable Task Scheduler defaults to the **Consumption** SKU in prod, as in dev. Dedicated is opt-in through `Parameters__dts_capacity_units`: 0, the default, means Consumption, and 1–3 means Dedicated (3 for high availability where the region offers it).
- Dev has no zone redundancy. Dev saves money on SKUs, not on structure.

## Alternatives considered

- **Dedicated DTS in prod**, as originally designed. In `southafricanorth`, 3 capacity units reported `redundancyState: None`, so it bought throughput (2,000 actions/s per CU) and 90-day retention but no availability. It costs about US$730 a month per CU. Consumption handles up to 500 actions/s, far above the sample workload.
- **`ConfigureInfrastructure` overrides or Bicep per resource.** Not needed, because the AppHost's settings were enough.

## Consequences

- DTS zone redundancy depends on the region. `redundancyState` is read-only, so check it before choosing Dedicated for availability.
- Consumption DTS has no high availability.

## Evidence

Spike S11 (2026-12-03), prod-shaped in `southafricanorth` for about 30 minutes. Values read back from ARM: the environment `zoneRedundant: true` with 3 replicas, SQL `GP_Gen5_2` `zoneRedundant: true`, and Service Bus Premium `zoneRedundant: true` with nothing set. Azure Managed Redis was also tested (`redundancyMode: ZR`) but was later removed from the template because nothing used it. The end-to-end Azure verification on 2026-12-08 confirmed the zone-redundant prod environment, SQL and Service Bus.

The spike code was in `spikes/S11-zone-redundancy` up to commit `2129602`.
