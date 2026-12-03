// S11: Durable Task Scheduler Dedicated with 3 capacity units (zone redundancy needs more than one).
param location string = resourceGroup().location
param capacity int = 3

resource scheduler 'Microsoft.DurableTask/schedulers@2026-02-01' = {
  name: take('dts${uniqueString(resourceGroup().id)}', 24)
  location: location
  properties: {
    sku: { name: 'Dedicated', capacity: capacity }
    ipAllowlist: [ '0.0.0.0/0' ]
  }
}

output redundancyState string = scheduler.properties.sku.redundancyState
