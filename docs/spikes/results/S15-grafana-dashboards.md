# S15 — Azure Monitor dashboards with Grafana, as code

- **Date**: 2026-12-03
- **Outcome**: pass. A Grafana JSON model in the repository was deployed by the AppHost as `Microsoft.Dashboard/dashboards`, and its panel queries return the custom metrics. One gap is still open: rendering in the portal has to be checked by eye.
- **Versions**: Aspire 17.0.0, `Microsoft.Dashboard` API 2026-09-01 (GA; `dashboardDefinitions` exists since 2025-09-01-preview)
- **Where**: `rg-spike-12` (`southafricanorth`, approved), shared with S10, S12 and S13.

## What was tested

[spikes/S12-dev-features/AppHost/Bicep](../../../spikes/S12-dev-features/AppHost/Bicep/):
- **`overview.json`:** a Grafana dashboard model with a `datasource`-type variable for the Azure Monitor data source (`grafana-azure-monitor-datasource`) and three panels:
  - messages handled per module (KQL over `customMetrics`);
  - outbox pending (KQL);
  - Worker replicas (the Azure Monitor metric).

  Resource IDs are placeholders.
- **`dashboard.bicep`:** a `Microsoft.Dashboard/dashboards` resource plus its `dashboardDefinitions/default` child. The `serializedData` value is the JSON with the placeholders replaced (`replace()` on the Application Insights ID, subscription and resource group).
- **The AppHost** reads the JSON file and passes it as a template parameter, with Application Insights' `id` output.

## Evidence

- **The resource provider** `Microsoft.Dashboard` (registered for the spike) offers `dashboards` and `dashboards/dashboardDefinitions` in `southafricanorth`, at API versions up to 2026-09-01.
- **Deployment.** `aspire deploy` deployed the dashboard. Reading `dashboardDefinitions/default` back gave the model with the real Application Insights resource ID and resource group in every panel.
- **Panel queries,** run against the same data:
  - messages handled per module returned rows per 5-minute bin for `a` and `b` (14, then 73 and 74);
  - outbox pending returned 3 per bin;
  - for Worker replicas, see S10: it must use **Average**, because the metric's Maximum stays at 1. The spike's panel used Maximum, and the template's will use Average.
- **Access.** Viewers need Reader on the dashboard resource and Monitoring Reader on the data (Microsoft Learn). Within the environment's resource group, the team's existing access covers both.
- **Not proven by the spike:** that the portal renders the panels with the `${ds}` data-source variable. The ARM resource and the queries are proven; the visual check needs a browser session in the portal. See the note under "Proposed design changes".

## Surprises / differences from the design docs

- The design says "Azure Monitor dashboards with Grafana, deployed as code from the AppHost". It works, but as a Bicep template: neither Aspire nor Azure.Provisioning knows `Microsoft.Dashboard/dashboards`.
- The JSON model can't hold the environment's resource IDs. Placeholders, replaced at deploy time, keep one committed file for every environment.

## Proposed design changes (approved 2026-12-03, applied)

None beyond the mechanism: `Infrastructure/Dashboards/overview.json` (Grafana model with placeholders) and `Infrastructure/Bicep/dashboard.bicep`. Open item: the first time the template's dashboard is deployed (phase 8, or a dev deploy), check it renders in the portal. Rendering is not part of the deploy's success.

## Cleanup done

See the S12 result (shared resource group `rg-spike-12`).
