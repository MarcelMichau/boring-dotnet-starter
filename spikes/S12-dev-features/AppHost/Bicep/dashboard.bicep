// S15: Azure Monitor dashboard with Grafana; the JSON model comes from the AppHost.
param location string = resourceGroup().location
param name string
param definition string
param appInsightsId string

resource dashboard 'Microsoft.Dashboard/dashboards@2026-09-01' = {
  name: name
  location: location
  properties: {}
}

resource model 'Microsoft.Dashboard/dashboards/dashboardDefinitions@2026-09-01' = {
  parent: dashboard
  name: 'default'
  properties: {
    serializedData: replace(replace(replace(definition, '__APPINSIGHTS_ID__', appInsightsId), '__SUBSCRIPTION__', subscription().subscriptionId), '__RESOURCE_GROUP__', resourceGroup().name)
  }
}

output dashboardId string = dashboard.id
