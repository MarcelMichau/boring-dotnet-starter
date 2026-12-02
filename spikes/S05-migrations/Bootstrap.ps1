param(
    [Parameter(Mandatory)] [string] $Subscription,
    [Parameter(Mandatory)] [string] $Location,
    [Parameter(Mandatory)] [string] $Repository,
    [ValidateSet('dev', 'prod')] [string[]] $Profiles = @('dev')
)

# S05 bootstrap (copied from S02): deploy identity for the dev shape. The RBAC condition's role list is derived from
# `aspire publish` output (S03 design change), not hand-maintained.
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

# Resolve the tenant from the subscription, never from the CLI default (S03).
$tenant = az account show --subscription $Subscription --query tenantId -o tsv
$repo = gh api "repos/$Repository" | ConvertFrom-Json
$oidc = gh api "repos/$Repository/actions/oidc/customization/sub" | ConvertFrom-Json
if (!$oidc.use_default -or [datetimeoffset]$repo.created_at -le [datetimeoffset]'2026-07-15') {
    throw 'This spike bootstrap requires the immutable default GitHub OIDC subject.'
}
$subjectPrefix = "repo:$($repo.owner.login)@$($repo.owner.id)/$($repo.name)@$($repo.id)"
$appHost = Join-Path $PSScriptRoot 'AppHost/S05.AppHost.csproj'

foreach ($profile in $Profiles) {
    $environment = "spike-05-$profile"
    $group = if ($profile -eq 'dev') { 'rg-spike-05' } else { 'rg-spike-05-prod' }

    # Roles the AppHost grants, from the published Bicep.
    $out = Join-Path ([IO.Path]::GetTempPath()) "s05-publish-$profile-$([guid]::NewGuid().ToString('N'))"
    aspire publish --non-interactive --environment $profile --apphost $appHost --output-path $out | Out-Null
    $roles = Get-ChildItem $out -Recurse -Filter *.bicep | Select-String -Pattern "roleDefinitions', '([0-9a-f-]{36})'" -AllMatches |
        ForEach-Object { $_.Matches.Groups[1].Value } | Sort-Object -Unique
    try { Remove-Item $out -Recurse -Force } catch { Write-Warning "Could not remove $out" }
    if (!$roles) { throw "No role assignments found in the $profile publish output." }
    "$profile roles granted by the AppHost: $($roles -join ', ')"
    $guids = $roles -join ', '
    $condition = @"
((!(ActionMatches{'Microsoft.Authorization/roleAssignments/write'})) OR
 (@Request[Microsoft.Authorization/roleAssignments:RoleDefinitionId] ForAnyOfAnyValues:GuidEquals {$guids}))
AND
((!(ActionMatches{'Microsoft.Authorization/roleAssignments/delete'})) OR
 (@Resource[Microsoft.Authorization/roleAssignments:RoleDefinitionId] ForAnyOfAnyValues:GuidEquals {$guids}))
"@

    if ((az group exists --name $group --subscription $Subscription) -eq 'true') { throw "Resource group $group already exists." }
    '{}' | gh api --method PUT "repos/$Repository/environments/$environment" --input - --jq '.name'
    az group create --name $group --location $Location --subscription $Subscription --query name -o tsv
    $identity = az identity create --name "id-$environment-deploy" --resource-group $group --location $Location --subscription $Subscription -o json | ConvertFrom-Json
    az identity federated-credential create --name github --identity-name $identity.name --resource-group $group --subscription $Subscription `
        --issuer https://token.actions.githubusercontent.com --audiences api://AzureADTokenExchange `
        --subject "${subjectPrefix}:environment:$environment" --query subject -o tsv

    $scope = "/subscriptions/$Subscription/resourceGroups/$group"
    $assignments = [ordered]@{ Contributor = 'b24988ac-6180-42a0-ab88-20f7382dd24c'; RbacAdministrator = 'f58310d9-a9f6-439a-9e8d-f62e7b41a168' }
    foreach ($role in $assignments.Keys) {
        $properties = @{
            roleDefinitionId = "/subscriptions/$Subscription/providers/Microsoft.Authorization/roleDefinitions/$($assignments[$role])"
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

    $variables = [ordered]@{
        AZURE_SUBSCRIPTION_ID = $Subscription
        AZURE_TENANT_ID = $tenant
        AZURE_RESOURCE_GROUP = $group
        AZURE_LOCATION = $Location
        AZURE_CLIENT_ID = $identity.clientId
        DEPLOY_PRINCIPAL_ID = $identity.principalId
    }
    foreach ($key in $variables.Keys) { gh variable set $key --repo $Repository --env $environment --body $variables[$key] }
}

# Wait until the role assignments are visible (S03: a login ~30s after assignment saw no subscription).
foreach ($profile in $Profiles) {
    $group = if ($profile -eq 'dev') { 'rg-spike-05' } else { 'rg-spike-05-prod' }
    $principal = az identity show --name "id-spike-05-$profile-deploy" --resource-group $group --subscription $Subscription --query principalId -o tsv
    for ($i = 0; $i -lt 30; $i++) {
        $count = az role assignment list --scope "/subscriptions/$Subscription/resourceGroups/$group" --subscription $Subscription --query "[?principalId=='$principal'].id" -o json | ConvertFrom-Json | Measure-Object | ForEach-Object Count
        if ([int]$count -ge 2) { "$profile role assignments visible"; break }
        Start-Sleep -Seconds 10
    }
}
