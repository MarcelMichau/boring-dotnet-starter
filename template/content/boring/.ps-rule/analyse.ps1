#!/usr/bin/env pwsh
# PSRule for Azure (Azure.Default) over `aspire publish` output for one environment (design-testing.md, layer 7).
# Run from the repository root, after `aspire publish --environment <env> --output-path <path>`:
#
#   pwsh .ps-rule/analyse.ps1 -Environment dev -PublishPath artifacts/publish/dev -SarifPath artifacts/ps-rule-dev.sarif
#
# Aspire publishes a subscription-scope main.bicep (infrastructure) and one module per compute resource, which Aspire
# deploys on its own with values from main's outputs. Each of those is compiled to ARM JSON and expanded with
# placeholder parameter values (PSRule's .bicepparam expansion loses most of main's resources, S14). The resource group
# is named psrule-<env>, so the environment shows in every resource ID and suppressions in .ps-rule/ can select on it.
# Fails on any failed or errored rule, and when a template can't be expanded.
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

# A value of the declared type for each parameter without a default. The names come from Aspire (resource outputs).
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

# main.bicep plus every module main doesn't reference (the compute resources).
$main = Join-Path $PublishPath 'main.bicep'
$referenced = Select-String -Path $main -Pattern "^module \w+ '([^']+)'" | ForEach-Object { (Resolve-Path (Join-Path $PublishPath $_.Matches[0].Groups[1].Value)).Path }
$templates = @((Resolve-Path $main).Path) + @(Get-ChildItem $PublishPath -Recurse -Filter *.bicep | Where-Object { $_.Directory.FullName -ne (Resolve-Path $PublishPath).Path -and $_.FullName -notin $referenced } | ForEach-Object FullName)

$objects = foreach ($template in $templates) {
    $name = [IO.Path]::GetFileNameWithoutExtension($template)
    $json = Join-Path $work "$name.json"
    az bicep build --file $template --outfile $json --only-show-errors
    if ($LASTEXITCODE -ne 0) { throw "bicep build failed for $template" }

    $parameters = @{}
    $declared = (Get-Content $json -Raw | ConvertFrom-Json -AsHashtable).parameters
    foreach ($key in $declared.Keys | Where-Object { -not $declared[$_].ContainsKey('defaultValue') }) {
        $parameters[$key] = @{ value = Get-PlaceholderValue $key $declared[$key].type }
    }

    $parameterFile = Join-Path $work "$name.parameters.json"
    @{ '$schema' = 'https://schema.management.azure.com/schemas/2019-04-01/deploymentParameters.json#'; contentVersion = '1.0.0.0'; parameters = $parameters } |
        ConvertTo-Json -Depth 10 | Set-Content $parameterFile
    Write-Host "Expanding $name ($($parameters.Count) placeholder parameters)"
    Export-AzRuleTemplateData -TemplateFile $json -ParameterFile $parameterFile -PassThru -ResourceGroup @{ name = $resourceGroup; location = $location }
}

# Gap filled (S14): Aspire emits NSG rules as child securityRules resources, which expansion nests under the NSG's
# `resources`, while PSRule's NSG rules read only the inline properties.securityRules. Copy them across.
foreach ($nsg in $objects | Where-Object type -eq 'Microsoft.Network/networkSecurityGroups') {
    $children = @($nsg.resources | Where-Object type -eq 'Microsoft.Network/networkSecurityGroups/securityRules' |
        ForEach-Object { [pscustomobject]@{ name = $_.name.Split('/')[-1]; properties = $_.properties } })
    if ($null -eq $nsg.properties) { $nsg | Add-Member -NotePropertyName properties -NotePropertyValue ([pscustomobject]@{}) -Force }
    $inline = @($nsg.properties.securityRules | Where-Object { $_ })
    $nsg.properties | Add-Member -NotePropertyName securityRules -NotePropertyValue @($inline + $children) -Force
}

Write-Host "Analysing $($objects.Count) resources from $($templates.Count) templates for $Environment"
$assert = @{ Module = 'PSRule.Rules.Azure'; Baseline = 'Azure.Default'; Option = 'ps-rule.yaml'; Outcome = 'Fail', 'Error' }
if ($SarifPath) {
    New-Item -ItemType Directory -Path (Split-Path $SarifPath) -Force | Out-Null
    $assert += @{ OutputFormat = 'Sarif'; OutputPath = $SarifPath }
}

$objects | Assert-PSRule @assert
