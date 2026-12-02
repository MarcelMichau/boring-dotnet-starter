extension 'br:mcr.microsoft.com/bicep/extensions/microsoftgraph/v1.0:1.0.0'

param uniqueName string
param displayName string
param permissions array
param docsClientAppId string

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
    preAuthorizedApplications: empty(docsClientAppId) ? [] : [
      {
        appId: docsClientAppId
        delegatedPermissionIds: map(scopes, s => s.id)
      }
    ]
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
output audience string = app.identifierUris[0]
