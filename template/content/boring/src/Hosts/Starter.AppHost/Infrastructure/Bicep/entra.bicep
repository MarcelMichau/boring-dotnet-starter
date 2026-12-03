// Entra app registrations for one environment (design-api-pipeline.md), deployed by `aspire deploy` as the deploy
// identity, which needs only Graph's Application.ReadWrite.OwnedBy. A single file with string parameters: `aspire
// publish` copies no Bicep modules and writes non-string parameters as '' (S04).
extension 'br:mcr.microsoft.com/bicep/extensions/microsoftgraph/v1.0:1.0.0'

@description('Filled in by Aspire for every Bicep deployment.')
param location string = resourceGroup().location
@description('Short application name; the API is registered as <appName>-api-<environmentName>.')
param appName string
param environmentName string
@description('JSON array of { scope, appRole } from the modules\' permission constants (scope and app role values must differ).')
param permissions string
@description('Dev only: the API container app name, for the docs client redirect URI. Empty = no docs client.')
param apiAppName string = ''
@description('Dev only: the Container Apps environment default domain.')
param containerAppsDomain string = ''

var apiUniqueName = '${appName}-api-${environmentName}'
var docsUniqueName = '${appName}-docs-${environmentName}'
var deployDocsClient = !empty(apiAppName)
// filter(): with no modules yet ('[]'), PSRule's template expansion yields an array holding one empty array, which
// would fail its expansion of the scopes below. In Azure the filter changes nothing.
var permissionList = filter(json(empty(permissions) ? '[]' : permissions), p => !empty(p))

// Stable IDs: guid() is deterministic, so redeploys keep every scope and role ID. map() rather than a for loop:
// PSRule's template expansion fails on a copy loop over an empty array (a repository with no modules yet).
var scopes = map(permissionList, p => {
  id: guid(apiUniqueName, 'scope', p.scope)
  value: p.scope
  type: 'User'
  isEnabled: true
  adminConsentDisplayName: p.scope
  adminConsentDescription: 'Allows ${p.scope} on behalf of the signed-in user.'
  userConsentDisplayName: p.scope
  userConsentDescription: 'Allows ${p.scope} on your behalf.'
})
var appRoles = map(permissionList, p => {
  id: guid(apiUniqueName, 'role', p.appRole)
  value: p.appRole
  displayName: p.appRole
  description: 'Allows ${p.scope} for a service.'
  allowedMemberTypes: ['Application']
  isEnabled: true
})

resource api 'Microsoft.Graph/applications@v1.0' = {
  uniqueName: apiUniqueName
  displayName: '${appName} API (${environmentName})'
  signInAudience: 'AzureADMyOrg'
  // The tenant's default app management policy accepts api://<name> only for apps receiving v2 tokens (S04).
  identifierUris: ['api://${apiUniqueName}']
  api: {
    requestedAccessTokenVersion: 2
    oauth2PermissionScopes: scopes
    // Pre-authorising the docs client happens in entra-preauth.bicep: Graph rejects pre-authorising a scope in the
    // request that adds it (S04).
  }
  appRoles: appRoles
}

resource apiPrincipal 'Microsoft.Graph/servicePrincipals@v1.0' = {
  appId: api.appId
}

// Dev only: public SPA client for Scalar (authorization code + PKCE, no secret). The redirect URI is built from the
// environment's default domain: passing the API's endpoint deadlocks `aspire deploy` (S04).
resource docs 'Microsoft.Graph/applications@v1.0' = if (deployDocsClient) {
  uniqueName: docsUniqueName
  displayName: '${appName} API docs (${environmentName})'
  signInAudience: 'AzureADMyOrg'
  spa: {
    redirectUris: ['https://${apiAppName}.${containerAppsDomain}/scalar/']
  }
}

resource docsPrincipal 'Microsoft.Graph/servicePrincipals@v1.0' = if (deployDocsClient) {
  appId: docs!.appId
}

output tenantId string = tenant().tenantId
output apiClientId string = api.appId
// v2 access tokens carry the client ID as `aud`; Identity.Web accepts only the configured audience (S04).
output audience string = api.appId
// What clients request tokens for: api://<name>/.default, or api://<name>/<scope>.
output identifierUri string = 'api://${apiUniqueName}'
output scopes string = string(scopes)
output docsClientId string = deployDocsClient ? docs!.appId : ''
output location string = location
