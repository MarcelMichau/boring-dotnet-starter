extension 'br:mcr.microsoft.com/bicep/extensions/microsoftgraph/v1.0:1.0.0'

param uniqueName string
param displayName string
param permissions array

// Stable IDs: guid() is deterministic, so redeploys keep each scope/role ID.
var scopes = map(permissions, p => {
  id: guid(uniqueName, 'scope', p)
  value: p
  type: 'User'
  isEnabled: true
  adminConsentDisplayName: p
  adminConsentDescription: 'Allows ${p}'
  userConsentDisplayName: p
  userConsentDescription: 'Allows ${p}'
})

resource app 'Microsoft.Graph/applications@v1.0' = {
  uniqueName: uniqueName
  displayName: displayName
  signInAudience: 'AzureADMyOrg'
  identifierUris: ['api://${uniqueName}']
  api: {
    requestedAccessTokenVersion: 2
    oauth2PermissionScopes: scopes
    // Pre-authorisation is applied by api-preauth.bicep afterwards: Graph rejects pre-authorising a
    // scope in the same request that adds it.
  }
  // Entra rejects an app whose scope and app role share a value (400 DuplicateValue), so roles get '.all'.
  appRoles: map(permissions, p => {
    id: guid(uniqueName, 'role', p)
    value: '${p}.all'
    displayName: p
    description: 'Allows ${p}'
    allowedMemberTypes: ['Application']
    isEnabled: true
  })
}

resource sp 'Microsoft.Graph/servicePrincipals@v1.0' = {
  appId: app.appId
}

output appId string = app.appId
// v2 access tokens carry the client ID as `aud`; the App ID URI is only what clients request.
output audience string = app.appId
output identifierUri string = app.identifierUris[0]
output scopes array = scopes
