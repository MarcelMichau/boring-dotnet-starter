# S11 — Zone redundancy from the AppHost

- **Date**: 2026-12-03
- **Outcome**: pass for the four resources in the design. The Container Apps environment, Azure SQL General Purpose (provisioned), Service Bus Premium and Azure Managed Redis are zone-redundant when the AppHost sets them, in `southafricanorth`. The Durable Task Scheduler Dedicated SKU with 3 capacity units did **not** report zone redundancy there.
- **Versions**: .NET SDK 11.0.100, Aspire 17.0.0, Azure.Provisioning.AppContainers 1.2.0, Azure.Provisioning.Sql 1.1.0, Azure.Provisioning.ServiceBus 1.1.0, Azure.Provisioning.RedisEnterprise 1.1.0, DTS ARM API 2026-02-01
- **Where**: `rg-spike-11`, `southafricanorth` (approved, prod-shaped, cost-bearing SKUs). Up for about 30 minutes.

## What was tested

[spikes/S11-zone-redundancy](../../../spikes/S11-zone-redundancy/) sets each resource the same way the template's `Infrastructure/*.cs` does:

| Resource | AppHost setting |
|---|---|
| Container Apps environment | Workload profiles, VNet-integrated (`/23`), `IsZoneRedundant = true`. A container app with 3 replicas |
| Azure SQL | `GP_Gen5`, 2 vCores, `IsZoneRedundant = true` |
| Service Bus | Premium, 1 messaging unit |
| Azure Managed Redis | Aspire's default `Balanced_B0`, `HighAvailability = Enabled` |
| Durable Task Scheduler | Bicep, `Dedicated` with `capacity: 3` |

## Evidence

- `aspire deploy` deployed everything in 8 minutes 49 seconds (environment 5:29, Redis 6:58, SQL 2:10).
- **Values read back from ARM:**
  - **Container Apps environment:** `zoneRedundant: true`, workload profile `consumption`, and 3 replicas running.
  - **Azure SQL:** `app-db`, `GP_Gen5_2`, `zoneRedundant: true`.
  - **Service Bus:** the namespace is `Premium` with `zoneRedundant: true`. Aspire sets nothing for this; Premium is zone-redundant by default in a region with zones.
  - **Managed Redis:** `highAvailability: Enabled`, `redundancyMode: ZR`.
  - **Durable Task Scheduler:** `sku: { name: Dedicated, capacity: 3, redundancyState: None }`.
- **Region support.** `southafricanorth` has availability zones. Every resource above except DTS accepted zone redundancy there.
- **DTS.**
  - Microsoft Learn says high availability on Dedicated "requires 3 CUs". That was satisfied, but the scheduler reported no redundancy, so zone redundancy for DTS isn't offered in this region (yet).
  - The price is US$1.00 per capacity unit per hour (about US$730 a month per CU).
  - Consumption has no HA at all.

## Surprises / differences from the design docs

- `design-environments.md` sizes prod DTS as "Dedicated SKU". In `southafricanorth`, Dedicated buys throughput (2,000 actions/s per CU) and 90-day retention, but not availability. One CU costs about US$730 a month; three cost about US$2,190.
- No change is needed for the other four. The template's `EnvironmentProfile.ZoneRedundant` and `RedisHighAvailability` already set exactly what was tested, and Service Bus needs no setting.

## Proposed design changes (approved 2026-12-03, applied)

1. **Prod DTS SKU.** Default prod to **Consumption**, like dev. It is pay per action, up to 500 actions/s, with 30-day retention. Make Dedicated opt-in with `Parameters__dts_capacity_units` (1–3; 3 for HA where the region offers it). This replaces "Dedicated SKU" in `design-environments.md`'s sizing table. The template's sample workload is far below 500 actions/s, and US$730 a month for no availability gain is hard to justify as a default.
2. **`design-environments.md`:** add that Service Bus Premium is zone-redundant by default in a region with zones, so the AppHost sets nothing for it; and that DTS zone redundancy depends on the region (`redundancyState` is read-only).

## Cleanup done

The cost-bearing resources were deleted first:
- the DTS scheduler;
- the Service Bus namespace;
- Redis.

Then:
- the container app;
- the environment, deleted directly;
- `rg-spike-11` itself.

A subscription query afterwards confirmed that `rg-spike-11` no longer exists.
