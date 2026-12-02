extension 'br:mcr.microsoft.com/bicep/extensions/microsoftgraph/v1.0:1.0.0'

@description('Filled in by Aspire for every Bicep deployment.')
param location string = resourceGroup().location
param appName string
param environmentName string
@description('Permission values from the modules (scopes for users, app roles for services).')
param permissions array
@description('Dev only: the API container app name. Empty = no docs client.')
param apiAppName string = ''
@description('Dev only: the Container Apps environment default domain.')
param containerAppsDomain string = ''

var deployDocsClient = !empty(apiAppName)
var docsRedirectUri = 'https://${apiAppName}.${containerAppsDomain}/scalar/'

module docsClient 'modules/docs-client-app.bicep' = if (deployDocsClient) {
  name: 'docs-client-app'
  params: {
    uniqueName: '${appName}-docs-${environmentName}'
    displayName: '${appName} API docs (${environmentName})'
    redirectUri: docsRedirectUri
  }
}

module apiApp 'modules/api-app.bicep' = {
  name: 'api-app'
  params: {
    uniqueName: '${appName}-api-${environmentName}'
    displayName: '${appName} API (${environmentName})'
    permissions: permissions
  }
}

module apiPreauth 'modules/api-preauth.bicep' = if (deployDocsClient) {
  name: 'api-preauth'
  params: {
    uniqueName: '${appName}-api-${environmentName}'
    displayName: '${appName} API (${environmentName})'
    scopes: apiApp.outputs.scopes
    docsClientAppId: docsClient!.outputs.appId
  }
}

output tenantId string = tenant().tenantId
output apiClientId string = apiApp.outputs.appId
output audience string = apiApp.outputs.audience
output docsClientId string = deployDocsClient ? docsClient!.outputs.appId : ''
output location string = location
