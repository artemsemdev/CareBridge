#Requires -Version 7.4
# In-memory fakes of Microsoft Graph and Key Vault for Test-SetupEntra.ps1: the only commands infra/entra/setup-entra.ps1
# uses outside PowerShell itself, Invoke-MgGraphRequest and Get-MgContext (Microsoft.Graph.Authentication) and
# Get-AzContext, Get-AzKeyVault, Get-AzKeyVaultSecret and Set-AzKeyVaultSecret (Az), plus Connect-MgGraph and
# Set-AzContext, which fail if they are called. The state lives in this module's scope, whichever script calls the
# fakes. The Graph fake keeps the objects the script creates, answers its filters from them, returns copies (as Graph
# returns JSON) and fails on any request it does not know, so a changed call shows up in the test. Every write is
# recorded before anything else happens, so a write that slips past the script's own ShouldProcess checks is seen.
# All IDs and values are synthetic.

Set-StrictMode -Version Latest
$script:State = @{ Store = $null; Writes = [System.Collections.Generic.List[string]]::new(); Vault = @{}; VaultExpires = @{} }

function Initialize-FakeTenant {
    <#
    .SYNOPSIS
        Starts over with an empty external tenant (only Microsoft Graph's service principal) and an empty vault.
    #>
    param(
        [Parameter(Mandatory)][string] $TenantId,
        [Parameter(Mandatory)][string] $SubscriptionId,
        [Parameter(Mandatory)][string] $VaultName
    )
    $script:State.TenantId = $TenantId
    $script:State.SubscriptionId = $SubscriptionId
    $script:State.VaultName = $VaultName
    $script:State.Store = @{
        applications      = [System.Collections.Generic.List[object]]::new()
        servicePrincipals = [System.Collections.Generic.List[object]]::new()
        grants            = [System.Collections.Generic.List[object]]::new()
        flows             = [System.Collections.Generic.List[object]]::new()
        users             = [System.Collections.Generic.List[object]]::new()
        assignments       = [System.Collections.Generic.List[object]]::new()
    }
    $script:State.Store.servicePrincipals.Add([pscustomobject]@{ id = 'sp-graph'; appId = '00000003-0000-0000-c000-000000000000'; appRoleAssignmentRequired = $false })
    $script:State.Vault = @{}
    $script:State.VaultExpires = @{}
    $script:State.Writes.Clear()
}

function Get-FakeState {
    <#
    .SYNOPSIS
        The fakes' state: Store (Graph objects), Writes (every write, in order), Vault (secret values), VaultExpires.
    #>
    return $script:State
}

function ConvertTo-Copy {
    <# A deep copy through JSON, as Graph returns: the script never holds a reference to the fake's objects. #>
    param([object] $Value)
    return ($Value | ConvertTo-Json -Depth 32 | ConvertFrom-Json -Depth 32)
}

function Get-FakeId {
    return [guid]::NewGuid().ToString()
}

function ConvertTo-GraphPage {
    param([object[]] $Items)
    return [pscustomobject]@{ value = @($Items) }
}

function Invoke-FakeGraphRoute {
    <# Answers one Graph v1.0 request from the store; anything it does not know fails the test. #>
    param([string] $Method, [string] $Path, [hashtable] $Data)
    $store = $script:State.Store

    switch -Regex ($Path) {
        '^organization' {
            return ConvertTo-GraphPage @([pscustomobject]@{ verifiedDomains = @([pscustomobject]@{ name = 'cbdev.onmicrosoft.com'; isInitial = $true }) })
        }
        "^applications\?\`$filter=tags/any\(t:t eq '(?<tag>[^']+)'\)$" {
            $tag = $Matches.tag
            return ConvertTo-GraphPage @($store.applications | Where-Object { $tag -in $_.tags })
        }
        '^applications$' {
            $app = ConvertTo-Copy ($Data + @{ id = (Get-FakeId); appId = (Get-FakeId); passwordCredentials = @() })
            $store.applications.Add($app)
            return $app
        }
        '^applications/(?<id>[^/]+)/addPassword$' {
            $app = $store.applications | Where-Object id -EQ $Matches.id
            $credential = [pscustomobject]@{
                keyId       = (Get-FakeId)
                displayName = $Data.passwordCredential.displayName
                endDateTime = $Data.passwordCredential.endDateTime
                secretText  = 'fake-secret-' + (Get-FakeId)
            }
            $app.passwordCredentials = @($app.passwordCredentials) + [pscustomobject]@{ keyId = $credential.keyId; displayName = $credential.displayName; endDateTime = $credential.endDateTime }
            return $credential
        }
        '^applications/(?<id>[^/]+)/removePassword$' {
            $app = $store.applications | Where-Object id -EQ $Matches.id
            $app.passwordCredentials = @($app.passwordCredentials | Where-Object keyId -NE $Data.keyId)
            return $null
        }
        '^applications/(?<id>[^/?]+)$' {
            $app = $store.applications | Where-Object id -EQ $Matches.id
            foreach ($key in $Data.Keys) {
                $app | Add-Member -NotePropertyName $key -NotePropertyValue (ConvertTo-Copy $Data[$key]) -Force
            }
            return $null
        }
        "^servicePrincipals\?\`$filter=appId eq '(?<appId>[^']+)'$" {
            $appId = $Matches.appId
            return ConvertTo-GraphPage @($store.servicePrincipals | Where-Object appId -EQ $appId)
        }
        '^servicePrincipals$' {
            $servicePrincipal = [pscustomobject]@{ id = (Get-FakeId); appId = $Data.appId; appRoleAssignmentRequired = $false }
            $store.servicePrincipals.Add($servicePrincipal)
            return $servicePrincipal
        }
        '^servicePrincipals/(?<id>[^/]+)/appRoleAssignedTo$' {
            $store.assignments.Add([pscustomobject]$Data)
            return $null
        }
        '^servicePrincipals/(?<id>[^/?]+)$' {
            $servicePrincipal = $store.servicePrincipals | Where-Object id -EQ $Matches.id
            $servicePrincipal.appRoleAssignmentRequired = $Data.appRoleAssignmentRequired
            return $null
        }
        "^oauth2PermissionGrants\?\`$filter=clientId eq '(?<client>[^']+)' and resourceId eq '(?<resource>[^']+)' and consentType eq 'AllPrincipals'$" {
            $client = $Matches.client
            $resource = $Matches.resource
            return ConvertTo-GraphPage @($store.grants | Where-Object { $_.clientId -eq $client -and $_.resourceId -eq $resource })
        }
        '^oauth2PermissionGrants$' {
            $store.grants.Add([pscustomobject]($Data + @{ id = (Get-FakeId) }))
            return $null
        }
        '^identity/authenticationEventsFlows$' {
            if ($Method -eq 'GET') {
                return ConvertTo-GraphPage $store.flows
            }

            if ($Data.onInteractiveAuthFlowStart.isSignUpAllowed) {
                throw 'Fake Graph: the user flow must not allow sign-up.'
            }

            $flow = [pscustomobject]@{ id = (Get-FakeId); displayName = $Data.displayName; apps = [System.Collections.Generic.List[string]]::new() }
            foreach ($app in $Data.conditions.applications.includeApplications) {
                $flow.apps.Add($app.appId)
            }
            $store.flows.Add($flow)
            return $flow
        }
        '^identity/authenticationEventsFlows/(?<id>[^/]+)/conditions/applications/includeApplications$' {
            $flow = $store.flows | Where-Object id -EQ $Matches.id
            if ($Method -eq 'GET') {
                return ConvertTo-GraphPage @($flow.apps | ForEach-Object { [pscustomobject]@{ appId = $_ } })
            }

            $flow.apps.Add($Data.appId)
            return $null
        }
        "^users\?\`$filter=identities/any\(c:c/issuerAssignedId eq '(?<email>[^']+)' and c/issuer eq '(?<issuer>[^']+)'\)$" {
            $email = $Matches.email
            $issuer = $Matches.issuer
            return ConvertTo-GraphPage @($store.users | Where-Object { $_.identities[0].issuerAssignedId -eq $email -and $_.identities[0].issuer -eq $issuer })
        }
        '^users$' {
            if ($Data.passwordProfile.password.Length -lt 16) {
                throw 'Fake Graph: the persona password is shorter than 16 characters.'
            }

            $user = [pscustomobject]@{ id = (Get-FakeId); displayName = $Data.displayName; identities = (ConvertTo-Copy $Data.identities); password = $Data.passwordProfile.password }
            $store.users.Add($user)
            return $user
        }
        '^users/(?<id>[^/]+)/appRoleAssignments$' {
            $id = $Matches.id
            return ConvertTo-GraphPage @($store.assignments | Where-Object principalId -EQ $id)
        }
        '^users/(?<id>[^/?]+)$' {
            $user = $store.users | Where-Object id -EQ $Matches.id
            $user.password = $Data.passwordProfile.password
            return $null
        }
        default {
            throw "Fake Graph: unexpected $Method $Path"
        }
    }
}

# --- Microsoft.Graph.Authentication ---------------------------------------------------------------------------------

function Connect-MgGraph {
    <#
    .SYNOPSIS
        Fake of Connect-MgGraph: never called, because the test passes -SkipConnect.
    #>
    throw 'Connect-MgGraph must not be called: the test runs the script with -SkipConnect.'
}

function Get-MgContext {
    <#
    .SYNOPSIS
        Fake of Get-MgContext: a Graph session in the synthetic external tenant.
    #>
    return [pscustomobject]@{ TenantId = $script:State.TenantId }
}

function Invoke-MgGraphRequest {
    <#
    .SYNOPSIS
        Fake of Invoke-MgGraphRequest: records every write and answers from the in-memory store.
    #>
    [CmdletBinding()]
    param([string] $Method, [string] $Uri, [string] $Body, [string] $ContentType, [string] $OutputType)

    $prefix = 'https://graph.microsoft.com/v1.0/'
    if (-not $Uri.StartsWith($prefix, [System.StringComparison]::Ordinal)) {
        throw "Fake Graph: not a Graph v1.0 URI: $Uri"
    }

    if ($OutputType -ne 'PSObject') {
        throw "Fake Graph: expected -OutputType PSObject, got '$OutputType'."
    }

    if ($Body -and $ContentType -ne 'application/json') {
        throw "Fake Graph: a request body must be sent as application/json, got '$ContentType'."
    }

    $path = [uri]::UnescapeDataString($Uri.Substring($prefix.Length))
    if ($Method -ne 'GET') {
        $script:State.Writes.Add("$Method $($path.Split('?')[0])")
    }

    $data = if ($Body) { $Body | ConvertFrom-Json -Depth 32 -AsHashtable } else { $null }
    $response = Invoke-FakeGraphRoute -Method $Method -Path $path -Data $data
    if ($null -eq $response) {
        return $null
    }

    return ConvertTo-Copy $response
}

# --- Az.Accounts and Az.KeyVault ------------------------------------------------------------------------------------

function Set-AzContext {
    <#
    .SYNOPSIS
        Fake of Set-AzContext: never called, because the test passes -SkipConnect.
    #>
    [Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseShouldProcessForStateChangingFunctions', '', Justification = 'A fake that must keep the Az cmdlet name; it only fails the test if it is called.')]
    param()
    throw 'Set-AzContext must not be called: the test runs the script with -SkipConnect.'
}

function Get-AzContext {
    <#
    .SYNOPSIS
        Fake of Get-AzContext: an Az session in the synthetic subscription.
    #>
    return [pscustomobject]@{ Subscription = [pscustomobject]@{ Id = $script:State.SubscriptionId } }
}

function Assert-FakeVaultName {
    param([string] $Name)
    if ($Name -ne $script:State.VaultName) {
        throw "Fake Key Vault: expected vault $($script:State.VaultName), got '$Name'."
    }
}

function Get-AzKeyVault {
    <#
    .SYNOPSIS
        Fake of Get-AzKeyVault: the synthetic vault.
    #>
    [CmdletBinding()]
    param([string] $VaultName)
    Assert-FakeVaultName $VaultName
    return [pscustomobject]@{ VaultName = $VaultName }
}

function Get-AzKeyVaultSecret {
    <#
    .SYNOPSIS
        Fake of Get-AzKeyVaultSecret: the secret's metadata when the vault has it.
    #>
    [CmdletBinding()]
    param([string] $VaultName, [string] $Name)
    Assert-FakeVaultName $VaultName
    if ($script:State.Vault.ContainsKey($Name)) {
        return [pscustomobject]@{ Name = $Name }
    }

    return $null
}

function Set-AzKeyVaultSecret {
    <#
    .SYNOPSIS
        Fake of Set-AzKeyVaultSecret: records the write and keeps the value in memory.
    #>
    [Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseShouldProcessForStateChangingFunctions', '', Justification = 'A fake that must keep the Az cmdlet name and record every call, so that the -WhatIf scenario sees a write that slips past the script''s own ShouldProcess.')]
    [CmdletBinding()]
    param([string] $VaultName, [string] $Name, [securestring] $SecretValue, [string] $ContentType, [hashtable] $Tag, [Nullable[datetime]] $Expires)

    $script:State.Writes.Add("SECRET $Name")
    Assert-FakeVaultName $VaultName
    if ($ContentType -ne 'text/plain' -or $Tag['managed-by'] -ne 'infra/entra/setup-entra.ps1' -or $Tag['app'] -ne 'carebridge') {
        throw "Fake Key Vault: secret $Name without the expected content type and tags."
    }

    $script:State.Vault[$Name] = [System.Net.NetworkCredential]::new('', $SecretValue).Password
    $script:State.VaultExpires[$Name] = $Expires
}

# The fakes, under the names setup-entra.ps1 calls, and the two functions the test drives them with.
Export-ModuleMember -Function @(
    'Initialize-FakeTenant', 'Get-FakeState'
    'Connect-MgGraph', 'Get-MgContext', 'Invoke-MgGraphRequest'
    'Set-AzContext', 'Get-AzContext', 'Get-AzKeyVault', 'Get-AzKeyVaultSecret', 'Set-AzKeyVaultSecret'
)
