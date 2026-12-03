// Durable Task Scheduler in Azure (design-environments.md, S13). Aspire's Durable Task integration only runs the
// emulator, so the scheduler, its task hub, the Worker's data-plane role and the private endpoint are declared here.

param location string = resourceGroup().location

@description('The task hub the Worker connects to.')
param taskHubName string

@description('0 = Consumption (pay per action); 1-3 = Dedicated capacity units (zone redundancy needs 3, where the region offers it). A string: Aspire passes template parameters as strings.')
@allowed([ '0', '1', '2', '3' ])
param capacityUnits string = '0'

var units = int(capacityUnits)

@description('The Worker identity\'s principal ID: it starts and runs orchestrations.')
param workerPrincipalId string

param vnetId string
param privateEndpointSubnetId string

resource scheduler 'Microsoft.DurableTask/schedulers@2026-02-01' = {
  name: take('dts${uniqueString(resourceGroup().id)}', 24)
  location: location
  properties: {
    sku: units == 0 ? { name: 'Consumption' } : { name: 'Dedicated', capacity: units }
    // Private endpoint only. The allow list must still be set; public access off makes it unreachable from outside.
    ipAllowlist: [ '0.0.0.0/0' ]
    publicNetworkAccess: 'Disabled'
  }
  tags: {
    'aspire-resource-name': 'workflows'
  }
}

resource taskHub 'Microsoft.DurableTask/schedulers/taskHubs@2026-02-01' = {
  parent: scheduler
  name: taskHubName
  properties: {}
}

// Durable Task Data Contributor: the narrower Durable Task Worker role can't schedule orchestrations (S13).
resource workerRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(taskHub.id, workerPrincipalId, '0ad04412-c4d5-4796-b79c-f76d14c8d402')
  scope: taskHub
  properties: {
    principalId: workerPrincipalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '0ad04412-c4d5-4796-b79c-f76d14c8d402')
  }
}

resource dnsZone 'Microsoft.Network/privateDnsZones@2024-06-01' = {
  name: 'privatelink.durabletask.io'
  location: 'global'

  resource link 'virtualNetworkLinks' = {
    name: 'vnet'
    location: 'global'
    properties: {
      virtualNetwork: { id: vnetId }
      registrationEnabled: false
    }
  }
}

resource privateEndpoint 'Microsoft.Network/privateEndpoints@2024-05-01' = {
  name: take('private_endpoints_workflows_pe-${uniqueString(resourceGroup().id)}', 64)
  location: location
  properties: {
    subnet: { id: privateEndpointSubnetId }
    privateLinkServiceConnections: [
      {
        name: 'workflows'
        properties: {
          privateLinkServiceId: scheduler.id
          groupIds: [ 'scheduler' ]
        }
      }
    ]
  }

  resource zoneGroup 'privateDnsZoneGroups' = {
    name: 'default'
    properties: {
      privateDnsZoneConfigs: [ { name: 'durabletask', properties: { privateDnsZoneId: dnsZone.id } } ]
    }
  }
}

output endpoint string = scheduler.properties.endpoint
output taskHubName string = taskHub.name
