param(
    [Parameter(Mandatory)] [string] $Subscription,
    [Parameter(Mandatory)] [string] $Tenant,
    [Parameter(Mandatory)] [string] $Location,
    [Parameter(Mandatory)] [string] $Repository
)

# S03: deploy identity = user-assigned MI + exact-subject OIDC credential, conditioned RBAC,
# and the Graph Application.ReadWrite.OwnedBy app role. Run as an Entra admin.
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$environment = 'spike-03'
$group = 'rg-spike-03'
$graphAppId = '00000003-0000-0000-c000-000000000000'
$ownedByRoleId = '18a4783c-866b-4cc7-a460-3d5e5662c884' # Application.ReadWrite.OwnedBy
$acrPull = '7f951dda-4ed3-4680-a7ca-43fe172d538d'

$repo = gh api "repos/$Repository" | ConvertFrom-Json
$oidc = gh api "repos/$Repository/actions/oidc/customization/sub" | ConvertFrom-Json
if (!$oidc.use_default -or [datetimeoffset]$repo.created_at -le [datetimeoffset]'2026-07-15') {
    throw 'This spike bootstrap requires the immutable default GitHub OIDC subject.'
}
$subject = "repo:$($repo.owner.login)@$($repo.owner.id)/$($repo.name)@$($repo.id):environment:$environment"

if ((az group exists --name $group --subscription $Subscription) -eq 'true') { throw "Resource group $group already exists." }
'{}' | gh api --method PUT "repos/$Repository/environments/$environment" --input - --jq '.name'
az group create --name $group --location $Location --subscription $Subscription --query name -o tsv
$identity = az identity create --name "id-$environment-deploy" --resource-group $group --location $Location --subscription $Subscription -o json | ConvertFrom-Json
az identity federated-credential create --name github --identity-name $identity.name --resource-group $group --subscription $Subscription `
    --issuer https://token.actions.githubusercontent.com --audiences api://AzureADTokenExchange --subject $subject --query subject -o tsv

# Azure RBAC on the resource group only.
$condition = @"
((!(ActionMatches{'Microsoft.Authorization/roleAssignments/write'})) OR
 (@Request[Microsoft.Authorization/roleAssignments:RoleDefinitionId] ForAnyOfAnyValues:GuidEquals {$acrPull}))
AND
((!(ActionMatches{'Microsoft.Authorization/roleAssignments/delete'})) OR
 (@Resource[Microsoft.Authorization/roleAssignments:RoleDefinitionId] ForAnyOfAnyValues:GuidEquals {$acrPull}))
"@
$scope = "/subscriptions/$Subscription/resourceGroups/$group"
$roles = [ordered]@{ Contributor = 'b24988ac-6180-42a0-ab88-20f7382dd24c'; RbacAdministrator = 'f58310d9-a9f6-439a-9e8d-f62e7b41a168' }
foreach ($role in $roles.Keys) {
    $properties = @{
        roleDefinitionId = "/subscriptions/$Subscription/providers/Microsoft.Authorization/roleDefinitions/$($roles[$role])"
        principalId = $identity.principalId
        principalType = 'ServicePrincipal'
    }
    if ($role -eq 'RbacAdministrator') { $properties.condition = $condition; $properties.conditionVersion = '2.0' }
    $body = New-TemporaryFile
    try {
        @{ properties = $properties } | ConvertTo-Json -Depth 5 -Compress | Set-Content -LiteralPath $body.FullName -Encoding utf8NoBOM
        az rest --method put --url "https://management.azure.com$scope/providers/Microsoft.Authorization/roleAssignments/$([guid]::NewGuid())?api-version=2022-04-01" `
            --body "@$($body.FullName)" --query 'properties.roleDefinitionId' -o tsv
    }
    finally { [IO.File]::Delete($body.FullName) }
}

# Microsoft Graph, in the subscription's tenant (az's default tenant may differ).
$token = az account get-access-token --tenant $Tenant --resource-type ms-graph --query accessToken -o tsv
$headers = @{ Authorization = "Bearer $token" }
$graph = 'https://graph.microsoft.com/v1.0'
$graphSp = Invoke-RestMethod -Headers $headers "$graph/servicePrincipals(appId='$graphAppId')?`$select=id"
$assignment = Invoke-RestMethod -Method Post -Headers $headers -ContentType 'application/json' -Uri "$graph/servicePrincipals/$($identity.principalId)/appRoleAssignments" `
    -Body (@{ principalId = $identity.principalId; resourceId = $graphSp.id; appRoleId = $ownedByRoleId } | ConvertTo-Json)
"Graph app role assigned: $($assignment.appRoleId) -> $($assignment.principalDisplayName)"

# An app registration the deploy identity does NOT own, for the negative test.
$foreign = Invoke-RestMethod -Method Post -Headers $headers -ContentType 'application/json' -Uri "$graph/applications" `
    -Body (@{ displayName = 'spike-03-foreign'; signInAudience = 'AzureADMyOrg' } | ConvertTo-Json)

$variables = [ordered]@{
    AZURE_SUBSCRIPTION_ID = $Subscription
    AZURE_TENANT_ID = $Tenant
    AZURE_RESOURCE_GROUP = $group
    AZURE_CLIENT_ID = $identity.clientId
    DEPLOY_PRINCIPAL_ID = $identity.principalId
    FOREIGN_APP_OBJECT_ID = $foreign.id
}
foreach ($key in $variables.Keys) { gh variable set $key --repo $Repository --env $environment --body $variables[$key] }
