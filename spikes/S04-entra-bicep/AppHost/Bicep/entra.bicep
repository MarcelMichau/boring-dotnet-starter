extension 'br:mcr.microsoft.com/bicep/extensions/microsoftgraph/v1.0:1.0.0'

@description('Filled in by Aspire for every Bicep deployment.')
param location string = resourceGroup().location
param appName string
param environmentName string
@description('Permission values from the modules (scopes for users, app roles for services).')
param permissions array
@description('Dev only: the API endpoint URL; the docs client redirects to its /scalar/ path. Empty = no docs client.')
param apiEndpoint string = ''

var deployDocsClient = !empty(apiEndpoint)
var docsRedirectUri = '${apiEndpoint}/scalar/'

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
    docsClientAppId: deployDocsClient ? docsClient!.outputs.appId : ''
  }
}

output tenantId string = tenant().tenantId
output apiClientId string = apiApp.outputs.appId
output audience string = apiApp.outputs.audience
output docsClientId string = deployDocsClient ? docsClient!.outputs.appId : ''
output location string = location
