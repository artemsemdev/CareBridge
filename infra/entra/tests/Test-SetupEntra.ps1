#Requires -Version 7.4
<#
.SYNOPSIS
    Runs infra/entra/setup-entra.ps1 against an in-memory fake of Microsoft Graph and Key Vault: no network, no sign-in,
    no tenant.

.DESCRIPTION
    The fakes (EntraFakes.psm1, next to this file) stand in for the Microsoft Graph and Az commands the script calls,
    keep what it creates in memory and record every write.

    Scenarios, each against the same synthetic tenant and vault (all IDs and values are made up):
    1. A first run on an empty tenant creates everything the realm file describes.
    2. A second run changes nothing (the app registrations are re-sent as a whole, by design).
    3. After the vault is recreated (teardown purges it), the next run creates a new client secret and resets the
       persona's password; the previous client secret stays for the overlap.
    4. -RotateClientSecret replaces the secret in the vault and removes all but the newest previous one.
    5. -WhatIf on an empty tenant writes nothing.

    Run it with PowerShell 7.4 or later; the azure-infra job in .github/workflows/ci.yml runs it on every pull request:
        pwsh -NoProfile -File infra/entra/tests/Test-SetupEntra.ps1
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$setupScript = Join-Path -Path $PSScriptRoot -ChildPath '..' -AdditionalChildPath 'setup-entra.ps1'
$tenantId = '11111111-1111-1111-1111-111111111111'
$subscriptionId = '22222222-2222-2222-2222-222222222222'
$vaultName = 'cb-dev-kv-abc123'
$graphAppId = '00000003-0000-0000-c000-000000000000'

Import-Module -Name (Join-Path -Path $PSScriptRoot -ChildPath 'EntraFakes.psm1') -Force

$script:Passed = 0

function Assert-True {
    param([Parameter(Mandatory)][bool] $Condition, [Parameter(Mandatory)][string] $Message)
    if (-not $Condition) {
        throw "FAILED: $Message"
    }

    $script:Passed++
    Write-Output "ok   $Message"
}

function Invoke-Setup {
    <# Runs setup-entra.ps1 against the fakes and returns its output as text; the writes start from empty. #>
    param([switch] $DryRun, [switch] $RotateClientSecret)
    $arguments = @{
        TenantId           = $tenantId
        Environment        = 'dev'
        SubscriptionId     = $subscriptionId
        KeyVaultName       = $vaultName
        BffUrl             = @('https://bff.example.test')
        SkipConnect        = $true
        RotateClientSecret = $RotateClientSecret.IsPresent
        WhatIf             = $DryRun.IsPresent
    }
    (Get-FakeState).Writes.Clear()
    return (& $setupScript @arguments) | Out-String
}

$state = Get-FakeState

# 1. First run on an empty tenant.
Initialize-FakeTenant -TenantId $tenantId -SubscriptionId $subscriptionId -VaultName $vaultName
$output = Invoke-Setup
$firstRunWrites = $state.Writes.Count
$store = $state.Store
Assert-True ($store.applications.Count -eq 7) '7 app registrations (BFF + 6 APIs)'
Assert-True ($store.servicePrincipals.Count -eq 8) '7 enterprise apps (+ Graph)'
Assert-True (@($store.servicePrincipals | Where-Object { $_.id -ne 'sp-graph' -and -not $_.appRoleAssignmentRequired }).Count -eq 0) 'assignment required everywhere'
Assert-True ($store.grants.Count -eq 7) 'consent: Graph + 6 APIs'
Assert-True (@($store.grants | Where-Object scope -EQ 'openid profile offline_access').Count -eq 1 -and @($store.grants | Where-Object scope -EQ 'access_as_user').Count -eq 6) 'granted scopes'
$bff = $store.applications | Where-Object { 'carebridge-dev-bff' -in $_.tags }
$graphAccess = @($bff.requiredResourceAccess | Where-Object resourceAppId -EQ $graphAppId)[0].resourceAccess
Assert-True (@($graphAccess | Where-Object { $_.id -match '^[0-9a-f-]{36}$' }).Count -eq 3) 'Graph permission ids'
Assert-True ($store.flows.Count -eq 1 -and $store.flows[0].apps.Count -eq 1 -and $store.flows[0].apps[0] -eq $bff.appId) 'one user flow with the BFF'
Assert-True ($store.users.Count -eq 4) '4 personas'
Assert-True ($store.assignments.Count -eq 28) '4 personas x 7 apps role assignments'
Assert-True ($state.Vault.Count -eq 5 -and $state.Vault.ContainsKey('bff-oidc-client-secret')) 'client secret + 4 passwords in the vault'
Assert-True ($null -ne $state.VaultExpires['bff-oidc-client-secret'] -and $null -eq $state.VaultExpires['persona-cora-password']) 'the client secret expires in Key Vault, the persona passwords do not'
Assert-True (@($bff.web.redirectUris) -contains 'https://bff.example.test/signin-oidc') 'redirect URI'
Assert-True (@($bff.requiredResourceAccess).Count -eq 7) 'BFF permissions: Graph + 6 APIs'
$api = $store.applications | Where-Object { 'carebridge-dev-api-carebridge-audit' -in $_.tags }
Assert-True ($api.api.requestedAccessTokenVersion -eq 2 -and $api.identifierUris[0] -eq "api://$tenantId/carebridge-audit") 'API v2 tokens and identifier URI'
Assert-True ($output -notmatch 'fake-secret-' -and $output -notmatch [regex]::Escape($store.users[0].password)) 'no secret in the output'
Assert-True ($output -match [regex]::Escape("https://cbdev.ciamlogin.com/$tenantId/v2.0")) 'authority printed'
$careManagementApi = $store.applications | Where-Object { 'carebridge-dev-api-carebridge-care-management' -in $_.tags }
Assert-True ($output -match ('"CAREBRIDGE_CARE_MANAGEMENT_API_CLIENT_ID":\s*"' + [regex]::Escape($careManagementApi.appId) + '"')) 'API client ID printed as a deployment variable (#203)'
Assert-True ($output -match ('"CAREBRIDGE_BFF_OIDC_CLIENT_ID":\s*"' + [regex]::Escape($bff.appId) + '"')) 'BFF client ID printed as a deployment variable'
$secretBefore = $state.Vault['bff-oidc-client-secret']

# 2. A second run changes nothing; the app registrations are always sent as a whole.
$null = Invoke-Setup
$secondRunWrites = @($state.Writes | Where-Object { $_ -notlike 'PATCH applications/*' })
Assert-True ($secondRunWrites.Count -eq 0) "second run changes nothing but the app PATCHes (got: $($secondRunWrites -join ', '))"
Assert-True ($state.Vault['bff-oidc-client-secret'] -eq $secretBefore) 'client secret kept'

# 3. The vault was recreated: a new client secret, a reset password, and the previous secret kept for the overlap.
$coraPasswordBefore = ($store.users | Where-Object { $_.identities[0].issuerAssignedId -eq 'cora@example.com' }).password
$state.Vault.Remove('persona-cora-password')
$state.Vault.Remove('bff-oidc-client-secret')
$null = Invoke-Setup
Assert-True (($state.Writes -contains 'SECRET persona-cora-password') -and ($state.Writes -contains 'SECRET bff-oidc-client-secret')) 'recreated vault: new client secret and reset password'
$coraPasswordAfter = ($store.users | Where-Object { $_.identities[0].issuerAssignedId -eq 'cora@example.com' }).password
Assert-True ($coraPasswordAfter -ne $coraPasswordBefore -and $state.Vault['persona-cora-password'] -eq $coraPasswordAfter) 'the reset password is the one in the vault'
Assert-True (@($bff.passwordCredentials).Count -eq 2) 'previous client secret kept for overlap'

# 4. Rotation: a new secret in the vault, the newest previous one kept, every older one removed.
$credentialsBefore = @($bff.passwordCredentials | Sort-Object { [datetime]$_.endDateTime })
$secretBeforeRotation = $state.Vault['bff-oidc-client-secret']
$null = Invoke-Setup -RotateClientSecret
$keyIdsAfter = @($bff.passwordCredentials.keyId)
Assert-True ($state.Vault['bff-oidc-client-secret'] -ne $secretBeforeRotation) '-RotateClientSecret stores a new client secret'
Assert-True ($keyIdsAfter.Count -eq 2 -and $credentialsBefore[0].keyId -notin $keyIdsAfter -and $credentialsBefore[1].keyId -in $keyIdsAfter) '-RotateClientSecret keeps the newest previous secret and removes the older one'

# 5. -WhatIf on an empty tenant.
Initialize-FakeTenant -TenantId $tenantId -SubscriptionId $subscriptionId -VaultName $vaultName
$null = Invoke-Setup -DryRun
Assert-True ($state.Writes.Count -eq 0) "-WhatIf on an empty tenant writes nothing (got: $($state.Writes -join ', '))"
Assert-True ($state.Vault.Count -eq 0 -and $state.Store.applications.Count -eq 0) '-WhatIf leaves the tenant and the vault empty'

Remove-Module -Name EntraFakes
Write-Output "$script:Passed assertions passed; the first run made $firstRunWrites writes."
