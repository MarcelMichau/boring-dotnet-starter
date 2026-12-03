// S13: Durable Task Scheduler + task hub + data-plane role for the worker identity.
param location string = resourceGroup().location
param principalId string
param roleDefinitionId string
param skuName string = 'Consumption'

resource scheduler 'Microsoft.DurableTask/schedulers@2025-11-01' = {
  name: take('dts${uniqueString(resourceGroup().id)}', 24)
  location: location
  properties: {
    sku: { name: skuName }
    ipAllowlist: [ '0.0.0.0/0' ]
  }
}

resource hub 'Microsoft.DurableTask/schedulers/taskHubs@2025-11-01' = {
  parent: scheduler
  name: 'hub'
  properties: {}
}

resource worker 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(hub.id, principalId, roleDefinitionId)
  scope: hub
  properties: {
    principalId: principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roleDefinitionId)
  }
}

output endpoint string = scheduler.properties.endpoint
output schedulerId string = scheduler.id
output taskHubName string = hub.name
