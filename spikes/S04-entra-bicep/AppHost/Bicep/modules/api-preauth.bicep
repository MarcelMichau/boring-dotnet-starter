extension 'br:mcr.microsoft.com/bicep/extensions/microsoftgraph/v1.0:1.0.0'

param uniqueName string
param displayName string
param scopes array
param docsClientAppId string

resource app 'Microsoft.Graph/applications@v1.0' = {
  uniqueName: uniqueName
  displayName: displayName
  api: {
    requestedAccessTokenVersion: 2
    oauth2PermissionScopes: scopes
    preAuthorizedApplications: [
      {
        appId: docsClientAppId
        delegatedPermissionIds: map(scopes, s => s.id)
      }
    ]
  }
}
