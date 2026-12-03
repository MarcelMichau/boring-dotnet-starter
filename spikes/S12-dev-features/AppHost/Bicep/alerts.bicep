// S12: an action group and a log alert over an OpenTelemetry metric in Application Insights.
param location string = resourceGroup().location
param appInsightsId string

resource group 'Microsoft.Insights/actionGroups@2024-10-01-preview' = {
  name: 'spike-alerts'
  location: 'global'
  properties: {
    groupShortName: 'spike'
    enabled: true
  }
}

resource outboxStuck 'Microsoft.Insights/scheduledQueryRules@2023-12-01' = {
  name: 'outbox-pending'
  location: location
  properties: {
    displayName: 'Outbox pending (spike)'
    description: 'See docs/runbooks.md#outbox-stuck'
    severity: 3
    enabled: true
    scopes: [ appInsightsId ]
    evaluationFrequency: 'PT5M'
    windowSize: 'PT5M'
    criteria: {
      allOf: [
        {
          query: 'customMetrics | where name == "starter.outbox.pending" | extend module = tostring(customDimensions.module) | summarize value = max(valueMax) by module'
          timeAggregation: 'Maximum'
          metricMeasureColumn: 'value'
          dimensions: [ { name: 'module', operator: 'Include', values: [ '*' ] } ]
          operator: 'GreaterThan'
          threshold: 2
          failingPeriods: { numberOfEvaluationPeriods: 1, minFailingPeriodsToAlert: 1 }
        }
      ]
    }
    actions: { actionGroups: [ group.id ] }
  }
}
