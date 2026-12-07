#!/usr/bin/env pwsh
param(
    [Parameter(Mandatory)][ValidateSet('dev', 'prod')][string] $Environment,
    [Parameter(Mandatory)][string] $PublishPath,
    [string] $SarifPath
)

$ErrorActionPreference = 'Stop'
Import-Module PSRule.Rules.Azure

$resourceGroup = "psrule-$Environment"
$location = 'swedencentral'
$work = Join-Path ([IO.Path]::GetTempPath()) "psrule-$Environment-$([Guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $work | Out-Null

function Get-PlaceholderValue([string] $name, [string] $type) {
    switch ($type.ToLowerInvariant()) {
        'int' { return 1 }
        'bool' { return $false }
        'array' { return @() }
        'object' { return @{} }
    }

    switch -Wildcard ($name) {
        'resourceGroupName' { return $resourceGroup }
        'location' { return $location }
        'principalId' { return '00000000-0000-0000-0000-000000000000' }
        '*_id' { return "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/$resourceGroup/providers/Microsoft.ManagedIdentity/userAssignedIdentities/$name" }
        '*port' { return '8080' }
        '*allowed_ips' { return '203.0.113.10/32' }
        default { return "placeholder-$name" }
    }
}

function Set-EmptyEntraPermissionLists($arm) {
    $entra = $arm.resources | Where-Object { $_.type -eq 'Microsoft.Resources/deployments' -and $_.name -eq 'entra' }
    if ($entra.properties.parameters.permissions.value -notin @('[]', '[[]')) {
        return $false
    }

    $entra.properties.template.variables.permissionList = @()
    $preauth = $arm.resources | Where-Object { $_.type -eq 'Microsoft.Resources/deployments' -and $_.name -eq 'entra-preauth' }
    if ($preauth) {
        $preauth.properties.template.variables.scopeList = @()
    }
    return $true
}

function Add-InlineNetworkSecurityRules($nsg) {
    $children = @($nsg.resources | Where-Object type -eq 'Microsoft.Network/networkSecurityGroups/securityRules' |
        ForEach-Object { [pscustomobject]@{ name = $_.name.Split('/')[-1]; properties = $_.properties } })
    if ($children.Count -eq 0) { return }

    if ($null -eq $nsg.properties) { $nsg | Add-Member -NotePropertyName properties -NotePropertyValue ([pscustomobject]@{}) -Force }
    $inline = @($nsg.properties.securityRules | Where-Object { $_ })
    $nsg.properties | Add-Member -NotePropertyName securityRules -NotePropertyValue @($inline + $children) -Force
}

$main = Join-Path $PublishPath 'main.bicep'
$referenced = Select-String -Path $main -Pattern "^module \w+ '([^']+)'" | ForEach-Object { (Resolve-Path (Join-Path $PublishPath $_.Matches[0].Groups[1].Value)).Path }
$templates = @((Resolve-Path $main).Path) + @(Get-ChildItem $PublishPath -Recurse -Filter *.bicep | Where-Object { $_.Directory.FullName -ne (Resolve-Path $PublishPath).Path -and $_.FullName -notin $referenced } | ForEach-Object FullName)

$objects = foreach ($template in $templates) {
    $name = [IO.Path]::GetFileNameWithoutExtension($template)
    $json = Join-Path $work "$name.json"
    az bicep build --file $template --outfile $json --only-show-errors
    if ($LASTEXITCODE -ne 0) { throw "bicep build failed for $template" }

    $arm = Get-Content $json -Raw | ConvertFrom-Json -AsHashtable -Depth 100
    if (Set-EmptyEntraPermissionLists $arm) {
        $arm | ConvertTo-Json -Depth 100 | Set-Content $json
    }

    $parameters = @{}
    $declared = $arm.parameters
    foreach ($key in $declared.Keys | Where-Object { -not $declared[$_].ContainsKey('defaultValue') }) {
        $parameters[$key] = @{ value = Get-PlaceholderValue $key $declared[$key].type }
    }

    $parameterFile = Join-Path $work "$name.parameters.json"
    @{ '$schema' = 'https://schema.management.azure.com/schemas/2019-04-01/deploymentParameters.json#'; contentVersion = '1.0.0.0'; parameters = $parameters } |
        ConvertTo-Json -Depth 10 | Set-Content $parameterFile
    Write-Host "Expanding $name ($($parameters.Count) placeholder parameters)"
    Export-AzRuleTemplateData -TemplateFile $json -ParameterFile $parameterFile -PassThru -ResourceGroup @{ name = $resourceGroup; location = $location }
}

foreach ($nsg in $objects | Where-Object type -eq 'Microsoft.Network/networkSecurityGroups') {
    Add-InlineNetworkSecurityRules $nsg
}

Write-Host "Analysing $($objects.Count) resources from $($templates.Count) templates for $Environment"
$assert = @{ Module = 'PSRule.Rules.Azure'; Baseline = 'Azure.Default'; Option = 'ps-rule.yaml'; Outcome = 'Fail', 'Error' }
if ($SarifPath) {
    New-Item -ItemType Directory -Path (Split-Path $SarifPath) -Force | Out-Null
    $assert += @{ OutputFormat = 'Sarif'; OutputPath = $SarifPath }
}

$objects | Assert-PSRule @assert
