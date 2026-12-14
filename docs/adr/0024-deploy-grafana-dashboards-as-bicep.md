# 0024. Deploy Azure Monitor dashboards with Grafana as Bicep

- **Status:** Accepted
- **Date:** 2026-12-03
- **Related:** [Observability: dashboards](../reference/alerts.md#dashboards-azure-monitor-dashboards-with-grafana-as-code)

## Context

Each environment needs an operational dashboard, committed as code and deployed by the AppHost. Azure Monitor dashboards with Grafana are free and are Azure resources, so ARM can deploy them.

## Decision

- Commit the dashboard as a Grafana JSON model, `Infrastructure/Dashboards/overview.json`, with placeholders for resource IDs.
- Deploy it with `Infrastructure/Bicep/dashboard.bicep`: a `Microsoft.Dashboard/dashboards` resource and its `dashboardDefinitions/default` child. The template replaces the placeholders with Application Insights' ID, the subscription and the resource group. The AppHost reads the JSON and passes it as a parameter.
- Neither Aspire nor Azure.Provisioning knows this resource type, hence Bicep.

## Alternatives considered

- **An Azure Monitor Workbook as code.** Not needed, because dashboards deploy cleanly.

## Consequences

- One committed model serves every environment.
- Viewers need Reader on the dashboard and Monitoring Reader on the data. Access to the environment's resource group covers both.
- Panels on replica counts use Average ([ADR 0019](0019-scale-the-worker-with-keda-and-managed-identity.md)).
- **Open item:** nobody has yet checked by eye that the portal renders the panels with the `${ds}` data-source variable. Rendering isn't part of a deploy's success.

## Evidence

Spike S15 (2026-12-03), on `Microsoft.Dashboard` API 2026-09-01. `aspire deploy` deployed the dashboard, and the definition read back held the real resource IDs in every panel. The panel queries returned the custom metrics. The end-to-end Azure verification on 2026-12-08 deployed the template's dashboard, and all 15 panel queries returned data. Visual rendering was not checked.

The spike code was in `spikes/S12-dev-features` up to commit `2129602`.
