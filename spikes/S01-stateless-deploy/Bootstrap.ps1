param(
    [Parameter(Mandatory)] [string] $Subscription,
    [Parameter(Mandatory)] [string] $Tenant,
    [Parameter(Mandatory)] [string] $Location,
    [Parameter(Mandatory)] [string] $Repository
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

# This spike uses a GitHub.com repository with the immutable default subject.
$repo = gh api "repos/$Repository" | ConvertFrom-Json
$oidc = gh api "repos/$Repository/actions/oidc/customization/sub" | ConvertFrom-Json
if (!$oidc.use_default -or [datetimeoffset]$repo.created_at -le [datetimeoffset]'2026-07-15') {
    throw 'This spike bootstrap requires the immutable default GitHub OIDC subject.'
}
$subjectPrefix = "repo:$($repo.owner.login)@$($repo.owner.id)/$($repo.name)@$($repo.id)"
$roles = @{
    Contributor = 'b24988ac-6180-42a0-ab88-20f7382dd24c'
    RbacAdministrator = 'f58310d9-a9f6-439a-9e8d-f62e7b41a168'
}
$condition = @'
((!(ActionMatches{'Microsoft.Authorization/roleAssignments/write'})) OR
 (@Request[Microsoft.Authorization/roleAssignments:RoleDefinitionId] ForAnyOfAnyValues:GuidEquals {7f951dda-4ed3-4680-a7ca-43fe172d538d}))
AND
((!(ActionMatches{'Microsoft.Authorization/roleAssignments/delete'})) OR
 (@Resource[Microsoft.Authorization/roleAssignments:RoleDefinitionId] ForAnyOfAnyValues:GuidEquals {7f951dda-4ed3-4680-a7ca-43fe172d538d}))
'@

foreach ($profile in 'dev', 'prod') {
    $environment = "spike-01-$profile"
    $group = if ($profile -eq 'dev') { 'rg-spike-01' } else { 'rg-spike-01-prod' }
    if ((az group exists --name $group --subscription $Subscription) -eq 'true') {
        throw "Resource group $group already exists."
    }

    '{}' | gh api --method PUT "repos/$Repository/environments/$environment" --input - --jq '.name'
    az group create --name $group --location $Location --subscription $Subscription --query name -o tsv
    $identity = az identity create --name "id-$environment-deploy" --resource-group $group --location $Location --subscription $Subscription -o json |
        ConvertFrom-Json
    az identity federated-credential create --name github --identity-name $identity.name --resource-group $group --subscription $Subscription `
        --issuer https://token.actions.githubusercontent.com --audiences api://AzureADTokenExchange `
        --subject "${subjectPrefix}:environment:$environment" --query subject -o tsv

    $scope = "/subscriptions/$Subscription/resourceGroups/$group"
    foreach ($role in $roles.Keys) {
        $properties = @{
            roleDefinitionId = "/subscriptions/$Subscription/providers/Microsoft.Authorization/roleDefinitions/$($roles[$role])"
            principalId = $identity.principalId
            principalType = 'ServicePrincipal'
        }
        if ($role -eq 'RbacAdministrator') {
            $properties.condition = $condition
            $properties.conditionVersion = '2.0'
        }

        $body = New-TemporaryFile
        try {
            @{ properties = $properties } | ConvertTo-Json -Depth 5 -Compress |
                Set-Content -LiteralPath $body.FullName -Encoding utf8NoBOM
            $assignment = [guid]::NewGuid()
            az rest --method put --url "https://management.azure.com$scope/providers/Microsoft.Authorization/roleAssignments/${assignment}?api-version=2022-04-01" `
                --body "@$($body.FullName)" --query 'properties.roleDefinitionId' -o tsv
        }
        finally {
            [IO.File]::Delete($body.FullName)
        }
    }

    $variables = @{
        AZURE_SUBSCRIPTION_ID = $Subscription
        AZURE_TENANT_ID = $Tenant
        AZURE_RESOURCE_GROUP = $group
        AZURE_LOCATION = $Location
        AZURE_CLIENT_ID = $identity.clientId
    }
    foreach ($key in $variables.Keys) {
        gh variable set $key --repo $Repository --env $environment --body $variables[$key]
    }
}
