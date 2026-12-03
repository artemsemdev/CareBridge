#Requires -Version 7.4
<#
.SYNOPSIS
    Checks infra/entra/setup-entra.ps1 without a tenant, a subscription or a network call (#60). Run by the azure-infra
    job in .github/workflows/ci.yml; run it locally the same way.

.DESCRIPTION
    Analyzer   PSScriptAnalyzer, at the version pinned below, on everything in infra/entra (the script, its fakes and its
               test) and on this script, with infra/entra/PSScriptAnalyzerSettings.psd1. Any diagnostic fails. The version is used when it
               is installed (GitHub's Ubuntu runner image ships one) and installed from the PowerShell Gallery otherwise.
    Plan       -PlanOnly prints the desired state from the Keycloak realm file: six APIs, four roles, four personas, the
               redirect URIs. Invalid input (a tenant ID that is not a GUID, an http:// BFF URL, an environment name with
               capitals) is rejected before anything runs.
    Fake       infra/entra/tests/Test-SetupEntra.ps1: the script against in-memory fakes of Microsoft Graph and Key Vault
               (first run, second run, recreated vault, rotation, -WhatIf).

    pwsh -NoProfile -File scripts/ci/verify-entra-setup.ps1                 # all three
    pwsh -NoProfile -File scripts/ci/verify-entra-setup.ps1 -Check Plan     # one of them

    Without PowerShell, in Docker (the .NET SDK image has pwsh for amd64 and arm64):
    docker run --rm -v "$PWD:/work:ro" -w /work mcr.microsoft.com/dotnet/sdk:10.0 pwsh -NoProfile -File scripts/ci/verify-entra-setup.ps1

.PARAMETER Check
    The checks to run: Analyzer, Plan, Fake. Default: all of them.
#>
[CmdletBinding()]
param(
    [ValidateSet('Analyzer', 'Plan', 'Fake')]
    [string[]] $Check = @('Analyzer', 'Plan', 'Fake')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# PSScriptAnalyzer pinned to an exact version (https://www.powershellgallery.com/packages/PSScriptAnalyzer). To update:
# change it here and in infra/entra/README.md, then run this script.
$analyzerVersion = [version]'1.25.0'

$repoRoot = (Resolve-Path -Path (Join-Path -Path $PSScriptRoot -ChildPath '..' -AdditionalChildPath '..')).Path
$entra = Join-Path -Path $repoRoot -ChildPath 'infra' -AdditionalChildPath 'entra'
$setupScript = Join-Path -Path $entra -ChildPath 'setup-entra.ps1'

# Synthetic identifiers: nothing here signs in anywhere.
$validArguments = @{
    TenantId       = '00000000-0000-0000-0000-000000000001'
    Environment    = 'dev'
    SubscriptionId = '00000000-0000-0000-0000-000000000002'
    KeyVaultName   = 'cb-dev-kv-abc123'
}

function Invoke-AnalyzerCheck {
    if (-not (Get-Module -ListAvailable -Name PSScriptAnalyzer | Where-Object Version -EQ $analyzerVersion)) {
        Write-Output "Installing PSScriptAnalyzer $analyzerVersion from the PowerShell Gallery..."
        Install-Module -Name PSScriptAnalyzer -RequiredVersion $analyzerVersion -Repository PSGallery -Scope CurrentUser -Force
    }

    Import-Module -Name PSScriptAnalyzer -RequiredVersion $analyzerVersion -Force
    $settings = Join-Path -Path $entra -ChildPath 'PSScriptAnalyzerSettings.psd1'
    # Two passes with the same settings, together covering every rule once: PSUseCorrectCasing alone, then every other
    # rule. On the first analysis in a new process, PSScriptAnalyzer (1.24.0 and 1.25.0) throws a NullReferenceException
    # from PSUseCorrectCasing (CommandInfo.Parameters) when it runs alongside the other rules, whatever the file; on its
    # own it does not. An error from the analyzer still fails the check.
    $analyzerErrors = [System.Collections.Generic.List[object]]::new()
    $results = foreach ($rules in @{ IncludeRule = 'PSUseCorrectCasing' }, @{ ExcludeRule = 'PSUseCorrectCasing' }) {
        foreach ($target in @{ Path = $entra; Recurse = $true }, @{ Path = $PSCommandPath }) {
            $passErrors = $null
            Invoke-ScriptAnalyzer @target @rules -Settings $settings -ErrorVariable passErrors -ErrorAction SilentlyContinue
            foreach ($passError in @($passErrors | Where-Object { $null -ne $_ })) {
                $analyzerErrors.Add($passError)
            }
        }
    }
    $results = @($results)
    foreach ($analyzerError in $analyzerErrors) {
        Write-Output "PSScriptAnalyzer error: $analyzerError"
    }
    if ($results.Count -gt 0) {
        $results | Format-Table -AutoSize ScriptName, Line, RuleName, Severity, Message | Out-String -Width 300 | Write-Output
    }

    if ($results.Count -gt 0 -or @($analyzerErrors).Count -gt 0) {
        throw "PSScriptAnalyzer $analyzerVersion reported $($results.Count) diagnostics and $(@($analyzerErrors).Count) errors."
    }

    Write-Output "PSScriptAnalyzer $analyzerVersion`: no diagnostics in infra/entra and $(Split-Path -Leaf $PSCommandPath)."
}

function Assert-Plan {
    param([Parameter(Mandatory)][bool] $Condition, [Parameter(Mandatory)][string] $Message)
    if (-not $Condition) {
        throw "-PlanOnly: $Message"
    }
}

function Get-ArgumentsWith {
    <# The valid arguments with one of them replaced. #>
    param([Parameter(Mandatory)][string] $Name, [Parameter(Mandatory)][object] $Value)
    $arguments = $validArguments.Clone()
    $arguments[$Name] = $Value
    return $arguments
}

function Assert-Rejected {
    <# The script must refuse these arguments at parameter binding, before it does anything. #>
    param([Parameter(Mandatory)][hashtable] $Arguments, [Parameter(Mandatory)][string] $Parameter, [Parameter(Mandatory)][string] $Why)
    try {
        $null = & $setupScript @Arguments -PlanOnly
    }
    catch [System.Management.Automation.ParameterBindingException] {
        if ($_.Exception.ParameterName -ne $Parameter) {
            throw "Expected $Why to be rejected on -$Parameter, but -$($_.Exception.ParameterName) was: $($_.Exception.Message)"
        }

        Write-Output "Rejected: $Why (-$Parameter)."
        return
    }

    throw "setup-entra.ps1 accepted $Why."
}

function Invoke-PlanCheck {
    $output = & $setupScript @validArguments -BffUrl 'https://bff.example.test' -PlanOnly | Out-String
    $plan = $output | ConvertFrom-Json -Depth 16
    Assert-Plan ($plan.TenantId -eq $validArguments.TenantId -and $plan.Environment -eq 'dev') 'tenant and environment'
    Assert-Plan (@($plan.Apis).Count -eq 6) "expected 6 APIs, got $(@($plan.Apis).Count)"
    Assert-Plan (@($plan.Roles.Value) -join ',' -eq 'CareCoordinator,Clinician,OpsManager,Auditor') "roles: $(@($plan.Roles.Value) -join ',')"
    Assert-Plan (@($plan.Personas.Name) -join ',' -eq 'cora,dr.lee,omar,ava') "personas: $(@($plan.Personas.Name) -join ',')"
    Assert-Plan ((@($plan.Personas.SecretName) -join ',') -eq 'persona-cora-password,persona-dr-lee-password,persona-omar-password,persona-ava-password') 'persona secret names'
    Assert-Plan ($plan.Apis[0].IdentifierUri -eq "api://$($validArguments.TenantId)/carebridge-care-management") 'identifier URI'
    Assert-Plan ($plan.Apis[0].ClientIdVariable -eq 'CAREBRIDGE_CARE_MANAGEMENT_API_CLIENT_ID') "client ID variable: $($plan.Apis[0].ClientIdVariable)"
    Assert-Plan ((@($plan.Bff.RedirectUris) -join ',') -eq 'https://bff.example.test/signin-oidc,https://bff.example.test/signout-callback-oidc') 'redirect URIs'
    Write-Output "-PlanOnly: $(@($plan.Apis).Count) APIs, $(@($plan.Roles).Count) roles, $(@($plan.Personas).Count) personas, $(@($plan.Bff.RedirectUris).Count) redirect URIs, from the realm file."

    Assert-Rejected -Arguments (Get-ArgumentsWith -Name TenantId -Value 'nope') -Parameter TenantId -Why 'a tenant ID that is not a GUID'
    Assert-Rejected -Arguments (Get-ArgumentsWith -Name BffUrl -Value 'http://insecure.example.test') -Parameter BffUrl -Why 'a BFF URL that is not https'
    Assert-Rejected -Arguments (Get-ArgumentsWith -Name BffUrl -Value 'https://bff.example.test/path') -Parameter BffUrl -Why 'a BFF URL with a path'
    Assert-Rejected -Arguments (Get-ArgumentsWith -Name Environment -Value 'Prod') -Parameter Environment -Why 'an environment name with capitals'
    Assert-Rejected -Arguments (Get-ArgumentsWith -Name KeyVaultName -Value 'kv') -Parameter KeyVaultName -Why 'a Key Vault name that is too short'
}

function Invoke-FakeCheck {
    & (Join-Path -Path $entra -ChildPath 'tests' -AdditionalChildPath 'Test-SetupEntra.ps1')
}

if ('Analyzer' -in $Check) {
    Invoke-AnalyzerCheck
}

if ('Plan' -in $Check) {
    Invoke-PlanCheck
}

if ('Fake' -in $Check) {
    Invoke-FakeCheck
}
