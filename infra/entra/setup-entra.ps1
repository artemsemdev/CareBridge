#Requires -Version 7.4
<#
.SYNOPSIS
    Configures CareBridge in a Microsoft Entra External ID tenant (#60, ADR-018 section 2): the BFF's app registration, one API
    per context audience, the demo personas and their role assignments. Idempotent; run it again after every change.

.DESCRIPTION
    Desired state, all derived from infra/keycloak/carebridge-realm.json so that Keycloak (local) and Entra (Azure) carry
    the same roles, audiences and personas:

    - One API app registration per context audience (carebridge-care-management, ...): identifier URI
      api://{tenant ID}/{audience}, v2 access tokens, the delegated scope access_as_user, the app roles CareCoordinator,
      Clinician, OpsManager and Auditor, and "Assignment required" on its enterprise application.
    - The BFF's app registration: a confidential web client with the redirect URIs {BffUrl}/signin-oidc and
      {BffUrl}/signout-callback-oidc, delegated permissions openid, profile, offline_access and every API's access_as_user
      (consented for the tenant), the same app roles (so the ID token carries the user's role) and "Assignment required".
    - Its client secret, written straight into the environment's Key Vault as secret bff-oidc-client-secret; the value
      is never printed, stored on disk or passed to a deployment. The BFF's container app reads it through a Key Vault
      reference with its own managed identity. A federated credential cannot replace it: Entra accepts a managed identity
      as an app's credential only when both are in the same tenant, and the subscription (with the managed identity) is
      in the workforce tenant, not in the external tenant (docs/architecture/identity.md).
    - A sign-in user flow (email with password, sign-up disabled) that the BFF uses.
    - The four personas as local accounts (email sign-in), each with a generated password that is written into the Key
      Vault as persona-{name}-password, and each assigned its role on the BFF and on every API.

    Nothing is deleted. Reads always run; with -WhatIf no change is made, and every change that would be made is listed.
    With -PlanOnly the desired state is printed from the realm file without signing in anywhere (used in CI).

    Why Microsoft Graph PowerShell (Invoke-MgGraphRequest) and Az PowerShell instead of 'az rest': the script talks to two
    tenants at once, Graph in the external tenant and Key Vault in the subscription's workforce tenant. Connect-MgGraph and
    Connect-AzAccount keep one session each, side by side, where the Azure CLI would have to switch its signed-in tenant
    between calls. PowerShell also gives -WhatIf/-Confirm through ShouldProcess and SecureString handling of the secrets,
    and PSScriptAnalyzer checks it. Only Microsoft.Graph.Authentication is used, with plain REST calls, so the script
    depends on the Graph v1.0 API and not on the generated Graph cmdlets.

    Prerequisites (one-time, manual; infra/entra/README.md): the external tenant, a Key Vault from
    'scripts/azure/deploy.sh <env> --key-vault-only', the Key Vault Secrets Officer role on that vault, and the modules
    Microsoft.Graph.Authentication, Az.Accounts and Az.KeyVault.

    Status: a reference for applying CareBridge to your own external tenant; this project does not deploy to Azure, so
    the script has never run against Microsoft Graph or Key Vault (out of scope). It is verified with PSScriptAnalyzer,
    -PlanOnly and against in-memory fakes of Graph and Key Vault (scripts/ci/verify-entra-setup.ps1); see
    docs/deployment/azure.md, "How it is verified locally".

.PARAMETER TenantId
    The external tenant's ID.

.PARAMETER Environment
    The CareBridge environment (dev, demo): part of every display name and tag, so one external tenant can serve several
    environments.

.PARAMETER SubscriptionId
    The subscription with the environment's Key Vault.

.PARAMETER KeyVaultName
    The environment's Key Vault (output keyvault_name of the deployment, cb-{env}-kv-{suffix}).

.PARAMETER BffUrl
    The BFF's browser-facing base URL, for example https://bff.{default domain of the Container Apps environment}. Leave it
    out on the first run, before the BFF exists; the redirect URIs are then left as they are. Several URLs are allowed
    (a custom domain next to the default one).

.PARAMETER RealmFile
    The Keycloak realm file with the roles, audiences and personas.

.PARAMETER RotateClientSecret
    Creates a new client secret and replaces the one in Key Vault, then removes the BFF's older secrets created by this
    script. Without it an existing secret in Key Vault is kept.

.PARAMETER PlanOnly
    Prints the desired state and exits; no sign-in, no network call.

.PARAMETER SkipConnect
    Uses the existing Connect-MgGraph and Connect-AzAccount sessions instead of signing in.

.EXAMPLE
    ./infra/entra/setup-entra.ps1 -PlanOnly -TenantId 00000000-0000-0000-0000-000000000000 -Environment dev -SubscriptionId 00000000-0000-0000-0000-000000000000 -KeyVaultName cb-dev-kv-abc123

.EXAMPLE
    ./infra/entra/setup-entra.ps1 -TenantId <external tenant ID> -Environment dev -SubscriptionId <subscription ID> -KeyVaultName cb-dev-kv-abc123 -BffUrl https://bff.example.azurecontainerapps.io -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^[0-9a-fA-F]{8}-([0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}$')]
    [string] $TenantId,

    [Parameter(Mandatory)]
    # Case-sensitive (ValidatePattern ignores case by default): the Aspire environment name is lowercase, as in deploy.sh.
    [ValidatePattern('^[a-z][a-z0-9]{1,7}$', Options = 'None')]
    [string] $Environment,

    [Parameter(Mandatory)]
    [ValidatePattern('^[0-9a-fA-F]{8}-([0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}$')]
    [string] $SubscriptionId,

    [Parameter(Mandatory)]
    [ValidatePattern('^[a-zA-Z][a-zA-Z0-9-]{1,22}[a-zA-Z0-9]$')]
    [string] $KeyVaultName,

    [ValidateScript({ $_ -match '^https://[^/]+$' })]
    [string[]] $BffUrl = @(),

    [string] $RealmFile = (Join-Path -Path $PSScriptRoot -ChildPath '..' -AdditionalChildPath 'keycloak', 'carebridge-realm.json'),

    [switch] $RotateClientSecret,

    [switch] $PlanOnly,

    [switch] $SkipConnect
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Microsoft Graph's well-known IDs: the Graph application and its delegated OpenID Connect permissions.
$GraphAppId = '00000003-0000-0000-c000-000000000000'
$GraphScopes = @(
    @{ Name = 'openid'; Id = '37f7f235-527c-4136-accd-4a02d197296e' }
    @{ Name = 'profile'; Id = '14dad69e-099b-42c9-810b-d002981feec1' }
    @{ Name = 'offline_access'; Id = '7427e0e9-2fba-42fe-b0c0-848c9e6a8182' }
)
$ApiScopeName = 'access_as_user'
$ClientSecretName = 'bff-oidc-client-secret'
$ClientSecretLifetimeDays = 180
$GraphPermissions = @(
    'Application.ReadWrite.All'
    'AppRoleAssignment.ReadWrite.All'
    'DelegatedPermissionGrant.ReadWrite.All'
    'User.ReadWrite.All'
    'EventListener.ReadWrite.All'
    'Organization.Read.All'
)

function ConvertTo-StableGuid {
    <# A GUID derived from a name (SHA-256), so app role and scope IDs are the same on every run and in every tenant. #>
    param([Parameter(Mandatory)][string] $Name)
    $hash = [System.Security.Cryptography.SHA256]::HashData([System.Text.Encoding]::UTF8.GetBytes("carebridge:$Name"))
    $bytes = $hash[0..15]
    $bytes[7] = ($bytes[7] -band 0x0F) -bor 0x50 # version 5-style
    $bytes[8] = ($bytes[8] -band 0x3F) -bor 0x80 # RFC 4122 variant
    return [guid]::new([byte[]]$bytes).ToString()
}

function Get-OptionalValue {
    <# A property of a JSON object, or $null when the object does not have it (the realm file omits empty values). #>
    param([Parameter(Mandatory)][object] $InputObject, [Parameter(Mandatory)][string] $Name)
    $property = $InputObject.PSObject.Properties[$Name]
    if ($null -eq $property) {
        return $null
    }

    return $property.Value
}

function Get-CareBridgePlan {
    <# The desired state, read from the Keycloak realm file. #>
    param(
        [Parameter(Mandatory)][string] $Path,
        [Parameter(Mandatory)][string] $Tenant,
        [Parameter(Mandatory)][string] $EnvironmentName,
        [Parameter(Mandatory)][string] $VaultName,
        [string[]] $BaseUrls = @()
    )

    $realm = Get-Content -Raw -Path $Path | ConvertFrom-Json -Depth 32
    $roles = @($realm.roles.realm | ForEach-Object {
            [pscustomobject]@{
                Value       = $_.name
                Id          = ConvertTo-StableGuid "role:$($_.name)"
                Description = (Get-OptionalValue $_ 'description') ?? $_.name
            }
        })
    $apis = @($realm.clients | Where-Object { Get-OptionalValue $_ 'bearerOnly' } | ForEach-Object {
            [pscustomobject]@{
                Audience         = $_.clientId
                IdentifierUri    = "api://$Tenant/$($_.clientId)"
                Scope            = "api://$Tenant/$($_.clientId)/$ApiScopeName"
                ScopeId          = ConvertTo-StableGuid "scope:$($_.clientId):$ApiScopeName"
                Tag              = "carebridge-$EnvironmentName-api-$($_.clientId)"
                DisplayName      = "CareBridge $EnvironmentName $($_.clientId)"
                # The deployment variable with the API's client ID, for example CAREBRIDGE_CARE_MANAGEMENT_API_CLIENT_ID for
                # carebridge-care-management; scripts/azure/deploy.sh passes it as the AppHost parameter
                # care-management-api-client-id, the audience the context API accepts (#203).
                ClientIdVariable = "CAREBRIDGE_$(($_.clientId -replace '^carebridge-', '').ToUpperInvariant().Replace('-', '_'))_API_CLIENT_ID"
            }
        })
    # Personas only: a service account user (serviceAccountClientId, the device simulator's, #73) is a machine identity,
    # which infra/entra/README.md documents but this script does not create.
    $personas = @($realm.users | Where-Object { -not (Get-OptionalValue $_ 'serviceAccountClientId') } | ForEach-Object {
            [pscustomobject]@{
                Name        = $_.username
                Email       = $_.email
                DisplayName = (@((Get-OptionalValue $_ 'firstName'), (Get-OptionalValue $_ 'lastName')) | Where-Object { $_ }) -join ' '
                Role        = @($_.realmRoles)[0]
                SecretName  = "persona-$($_.username -replace '[^a-z0-9]', '-')-password"
            }
        })

    if ($roles.Count -eq 0 -or $apis.Count -eq 0 -or $personas.Count -eq 0) {
        throw "The realm file $Path has no roles, bearer-only API clients or users."
    }

    foreach ($persona in $personas) {
        if ($persona.Role -notin $roles.Value) {
            throw "Persona $($persona.Name) has role '$($persona.Role)', which is not a realm role."
        }
    }

    return [pscustomobject]@{
        Environment = $EnvironmentName
        TenantId    = $Tenant
        Bff         = [pscustomobject]@{
            Tag          = "carebridge-$EnvironmentName-bff"
            DisplayName  = "CareBridge $EnvironmentName BFF"
            RedirectUris = @($BaseUrls | ForEach-Object { "$_/signin-oidc"; "$_/signout-callback-oidc" })
        }
        Roles       = $roles
        Apis        = $apis
        Personas    = $personas
        UserFlow    = "CareBridge $EnvironmentName sign-in"
        KeyVault    = $VaultName
    }
}

function Invoke-Graph {
    <# One Microsoft Graph v1.0 call; returns the parsed JSON. #>
    param(
        [Parameter(Mandatory)][ValidateSet('GET', 'POST', 'PATCH', 'DELETE')][string] $Method,
        [Parameter(Mandatory)][string] $Path,
        [object] $Body
    )
    $request = @{ Method = $Method; Uri = "https://graph.microsoft.com/v1.0/$Path"; OutputType = 'PSObject' }
    if ($null -ne $Body) {
        $request.Body = $Body | ConvertTo-Json -Depth 32 -Compress
        $request.ContentType = 'application/json'
    }
    return Invoke-MgGraphRequest @request
}

function Get-GraphItem {
    <# The single object a filter selects, or $null; more than one is an error, since the filters are unique keys. #>
    param([Parameter(Mandatory)][string] $Collection, [Parameter(Mandatory)][string] $Filter)
    $items = @((Invoke-Graph -Method GET -Path "$Collection`?`$filter=$([uri]::EscapeDataString($Filter))").value)
    if ($items.Count -gt 1) {
        throw "More than one object in $Collection matches $Filter; remove the duplicates first."
    }
    return $items | Select-Object -First 1
}

function Get-GeneratedPassword {
    <# 24 random characters with all four character classes, as a SecureString. #>
    $classes = @('ABCDEFGHJKLMNPQRSTUVWXYZ', 'abcdefghijkmnopqrstuvwxyz', '23456789', '!@#%^*-_=+')
    $all = -join $classes
    $characters = [System.Collections.Generic.List[char]]::new()
    foreach ($class in $classes) {
        $characters.Add($class[[System.Security.Cryptography.RandomNumberGenerator]::GetInt32($class.Length)])
    }
    while ($characters.Count -lt 24) {
        $characters.Add($all[[System.Security.Cryptography.RandomNumberGenerator]::GetInt32($all.Length)])
    }
    $secure = [securestring]::new()
    foreach ($index in 0..($characters.Count - 1)) {
        # Fisher-Yates over the remaining characters, so the class characters are not always first.
        $pick = [System.Security.Cryptography.RandomNumberGenerator]::GetInt32($index, $characters.Count)
        $characters[$index], $characters[$pick] = $characters[$pick], $characters[$index]
        $secure.AppendChar($characters[$index])
    }
    $secure.MakeReadOnly()
    return $secure
}

function ConvertTo-PasswordProfile {
    <# The Graph passwordProfile for a persona: the only place the generated password is in clear text, never written anywhere. #>
    param([Parameter(Mandatory)][securestring] $Value)
    $passwordProfile = @{ forceChangePasswordNextSignIn = $false }
    $passwordProfile['password'] = [System.Net.NetworkCredential]::new('', $Value).Password
    return $passwordProfile
}

function Test-VaultSecret {
    param([Parameter(Mandatory)][string] $Name)
    return $null -ne (Get-AzKeyVaultSecret -VaultName $KeyVaultName -Name $Name -ErrorAction SilentlyContinue)
}

function Save-VaultSecret {
    param([Parameter(Mandatory)][string] $Name, [Parameter(Mandatory)][securestring] $Value, [datetime] $Expires)
    $secret = @{
        VaultName   = $KeyVaultName
        Name        = $Name
        SecretValue = $Value
        ContentType = 'text/plain'
        Tag         = @{ app = 'carebridge'; env = $Environment; 'managed-by' = 'infra/entra/setup-entra.ps1' }
    }
    if ($Expires) {
        $secret.Expires = $Expires.ToUniversalTime()
    }
    $null = Set-AzKeyVaultSecret @secret
}

function ConvertTo-ReadOnlySecureString {
    <# Moves a secret that Graph returned into a SecureString, without ConvertTo-SecureString -AsPlainText. #>
    param([Parameter(Mandatory)][string] $Value)
    $secure = [securestring]::new()
    foreach ($character in $Value.ToCharArray()) {
        $secure.AppendChar($character)
    }
    $secure.MakeReadOnly()
    return $secure
}

function Set-AppRegistration {
    <# Creates or updates an app registration selected by its tag; returns the application. #>
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)][string] $Tag, [Parameter(Mandatory)][hashtable] $Desired)

    $existing = Get-GraphItem -Collection 'applications' -Filter "tags/any(t:t eq '$Tag')"
    $Desired.tags = @($Tag, 'carebridge')
    if ($null -eq $existing) {
        if ($PSCmdlet.ShouldProcess($Desired.displayName, 'Create app registration')) {
            return Invoke-Graph -Method POST -Path 'applications' -Body $Desired
        }

        return [pscustomobject]@{ id = "(new $Tag)"; appId = "(new $Tag)"; passwordCredentials = @() }
    }

    if ($PSCmdlet.ShouldProcess($Desired.displayName, 'Update app registration')) {
        $null = Invoke-Graph -Method PATCH -Path "applications/$($existing.id)" -Body $Desired
    }

    return $existing
}

function Set-ServicePrincipal {
    <# The enterprise application of an app registration, with "Assignment required" on. #>
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)][object] $Application, [Parameter(Mandatory)][string] $DisplayName)

    $servicePrincipal = Get-GraphItem -Collection 'servicePrincipals' -Filter "appId eq '$($Application.appId)'"
    if ($null -eq $servicePrincipal) {
        if ($PSCmdlet.ShouldProcess($DisplayName, 'Create enterprise application')) {
            $servicePrincipal = Invoke-Graph -Method POST -Path 'servicePrincipals' -Body @{ appId = $Application.appId }
        }
        else {
            return [pscustomobject]@{ id = "(new SP of $DisplayName)"; appRoleAssignmentRequired = $true }
        }
    }

    if (-not $servicePrincipal.appRoleAssignmentRequired -and $PSCmdlet.ShouldProcess($DisplayName, 'Require user assignment')) {
        $null = Invoke-Graph -Method PATCH -Path "servicePrincipals/$($servicePrincipal.id)" -Body @{ appRoleAssignmentRequired = $true }
    }

    return $servicePrincipal
}

function Get-CareBridgeAppRole {
    param([Parameter(Mandatory)][object[]] $Roles)
    return @($Roles | ForEach-Object {
            @{
                id                 = $_.Id
                value              = $_.Value
                displayName        = $_.Value
                description        = $_.Description
                allowedMemberTypes = @('User')
                isEnabled          = $true
            }
        })
}

$plan = Get-CareBridgePlan -Path $RealmFile -Tenant $TenantId -EnvironmentName $Environment -VaultName $KeyVaultName -BaseUrls $BffUrl

if ($PlanOnly) {
    $plan | ConvertTo-Json -Depth 8
    return
}

if (-not $SkipConnect) {
    Connect-MgGraph -TenantId $TenantId -Scopes $GraphPermissions -NoWelcome
    $null = Set-AzContext -Subscription $SubscriptionId
}

$context = Get-MgContext
if ($null -eq $context -or $context.TenantId -ne $TenantId) {
    throw "Microsoft Graph is not connected to tenant $TenantId. Run Connect-MgGraph -TenantId $TenantId first or drop -SkipConnect."
}

if ((Get-AzContext).Subscription.Id -ne $SubscriptionId) {
    throw "Az PowerShell is not set to subscription $SubscriptionId. Run Set-AzContext -Subscription $SubscriptionId first or drop -SkipConnect."
}

if ($null -eq (Get-AzKeyVault -VaultName $KeyVaultName)) {
    throw "Key Vault $KeyVaultName was not found in subscription $SubscriptionId. Create it with 'scripts/azure/deploy.sh $Environment --key-vault-only'."
}

$organization = @((Invoke-Graph -Method GET -Path 'organization?$select=verifiedDomains').value)[0]
$initialDomain = @($organization.verifiedDomains | Where-Object { $_.isInitial })[0].name
$subdomain = $initialDomain.Split('.')[0]
Write-Verbose "External tenant $TenantId, initial domain $initialDomain."

# 1. One API per context audience.
$apiApps = @{}
$apiServicePrincipals = @{}
foreach ($api in $plan.Apis) {
    $application = Set-AppRegistration -Tag $api.Tag -Desired @{
        displayName    = $api.DisplayName
        signInAudience = 'AzureADMyOrg'
        identifierUris = @($api.IdentifierUri)
        appRoles       = Get-CareBridgeAppRole $plan.Roles
        api            = @{
            requestedAccessTokenVersion = 2
            oauth2PermissionScopes      = @(@{
                    id                      = $api.ScopeId
                    value                   = $ApiScopeName
                    type                    = 'User'
                    isEnabled               = $true
                    adminConsentDisplayName = "Access $($api.Audience) as the signed-in user"
                    adminConsentDescription = "Lets the CareBridge BFF call $($api.Audience) on behalf of the signed-in user."
                    userConsentDisplayName  = "Access $($api.Audience) as you"
                    userConsentDescription  = "Lets CareBridge call $($api.Audience) on your behalf."
                })
        }
    }
    $apiApps[$api.Audience] = $application
    $apiServicePrincipals[$api.Audience] = Set-ServicePrincipal -Application $application -DisplayName $api.DisplayName
}

# 2. The BFF: a confidential web client with delegated access to Graph's sign-in scopes and every API.
$requiredResourceAccess = @(
    @{ resourceAppId = $GraphAppId; resourceAccess = @($GraphScopes | ForEach-Object { @{ id = $_.Id; type = 'Scope' } }) }
) + @($plan.Apis | ForEach-Object {
        @{ resourceAppId = $apiApps[$_.Audience].appId; resourceAccess = @(@{ id = $_.ScopeId; type = 'Scope' }) }
    })
$bffDesired = @{
    displayName            = $plan.Bff.DisplayName
    signInAudience         = 'AzureADMyOrg'
    appRoles               = Get-CareBridgeAppRole $plan.Roles
    requiredResourceAccess = $requiredResourceAccess
}
# 'web' is replaced as a whole by an update, so it is only sent with the redirect URIs; without -BffUrl it stays as it is.
if ($plan.Bff.RedirectUris.Count -gt 0) {
    $bffDesired.web = @{
        redirectUris          = $plan.Bff.RedirectUris
        implicitGrantSettings = @{ enableIdTokenIssuance = $false; enableAccessTokenIssuance = $false }
    }
}
$bffApp = Set-AppRegistration -Tag $plan.Bff.Tag -Desired $bffDesired
$bffServicePrincipal = Set-ServicePrincipal -Application $bffApp -DisplayName $plan.Bff.DisplayName

# 3. The client secret, straight into Key Vault.
$secretDisplayName = "carebridge-$Environment-keyvault"
if ($RotateClientSecret -or -not (Test-VaultSecret -Name $ClientSecretName)) {
    if ($PSCmdlet.ShouldProcess("$KeyVaultName/$ClientSecretName", 'Create a BFF client secret and store it in Key Vault')) {
        $expires = (Get-Date).ToUniversalTime().AddDays($ClientSecretLifetimeDays)
        $credential = Invoke-Graph -Method POST -Path "applications/$($bffApp.id)/addPassword" -Body @{
            passwordCredential = @{ displayName = $secretDisplayName; endDateTime = $expires.ToString('o') }
        }
        $value = ConvertTo-ReadOnlySecureString $credential.secretText
        $credential.secretText = $null
        Save-VaultSecret -Name $ClientSecretName -Value $value -Expires $expires

        # The running BFF keeps using the previous secret until its container app reads the new version (Container Apps
        # refreshes Key Vault references, a new revision reads it at once), so the newest previous secret stays valid;
        # any older one of this script is removed.
        $previous = @($bffApp.passwordCredentials |
                Where-Object { $_.displayName -eq $secretDisplayName -and $_.keyId -ne $credential.keyId } |
                Sort-Object { [datetime]$_.endDateTime } -Descending)
        foreach ($old in ($previous | Select-Object -Skip 1)) {
            $null = Invoke-Graph -Method POST -Path "applications/$($bffApp.id)/removePassword" -Body @{ keyId = $old.keyId }
        }
    }
}

# 4. Tenant-wide consent for the BFF's delegated permissions (Graph sign-in scopes and access_as_user on every API).
$graphServicePrincipal = Get-GraphItem -Collection 'servicePrincipals' -Filter "appId eq '$GraphAppId'"
$grants = @(@{ Resource = $graphServicePrincipal; Scope = (($GraphScopes | ForEach-Object { $_.Name }) -join ' '); Name = 'Microsoft Graph' }) + @($plan.Apis | ForEach-Object {
        @{ Resource = $apiServicePrincipals[$_.Audience]; Scope = $ApiScopeName; Name = $_.Audience }
    })
foreach ($grant in $grants) {
    $existing = if ($bffServicePrincipal.id -like '(new*' -or $grant.Resource.id -like '(new*') { $null } else {
        Get-GraphItem -Collection 'oauth2PermissionGrants' -Filter "clientId eq '$($bffServicePrincipal.id)' and resourceId eq '$($grant.Resource.id)' and consentType eq 'AllPrincipals'"
    }
    if ($null -eq $existing) {
        if ($PSCmdlet.ShouldProcess($grant.Name, "Grant the BFF '$($grant.Scope)' for all users")) {
            $null = Invoke-Graph -Method POST -Path 'oauth2PermissionGrants' -Body @{
                clientId = $bffServicePrincipal.id; consentType = 'AllPrincipals'; resourceId = $grant.Resource.id; scope = $grant.Scope
            }
        }
    }
    elseif ($existing.scope -ne $grant.Scope -and $PSCmdlet.ShouldProcess($grant.Name, "Set the BFF's grant to '$($grant.Scope)'")) {
        $null = Invoke-Graph -Method PATCH -Path "oauth2PermissionGrants/$($existing.id)" -Body @{ scope = $grant.Scope }
    }
}

# 5. The sign-in user flow: email with password, no self-service sign-up (the personas are the only accounts).
$flows = @((Invoke-Graph -Method GET -Path 'identity/authenticationEventsFlows').value | Where-Object { $_.displayName -eq $plan.UserFlow })
$emailInput = @{
    attribute        = 'email'
    label            = 'Email Address'
    inputType        = 'text'
    hidden           = $true
    editable         = $false
    writeToDirectory = $true
    required         = $true
}
if ($flows.Count -eq 0) {
    if ($PSCmdlet.ShouldProcess($plan.UserFlow, 'Create the sign-in user flow for the BFF')) {
        $null = Invoke-Graph -Method POST -Path 'identity/authenticationEventsFlows' -Body @{
            '@odata.type'                    = '#microsoft.graph.externalUsersSelfServiceSignUpEventsFlow'
            displayName                      = $plan.UserFlow
            conditions                       = @{ applications = @{ includeApplications = @(@{ appId = $bffApp.appId }) } }
            onAuthenticationMethodLoadStart  = @{
                '@odata.type'     = '#microsoft.graph.onAuthenticationMethodLoadStartExternalUsersSelfServiceSignUp'
                identityProviders = @(@{ id = 'EmailPassword-OAUTH' })
            }
            onInteractiveAuthFlowStart       = @{
                '@odata.type'   = '#microsoft.graph.onInteractiveAuthFlowStartExternalUsersSelfServiceSignUp'
                isSignUpAllowed = $false
            }
            onAttributeCollection            = @{
                '@odata.type'           = '#microsoft.graph.onAttributeCollectionExternalUsersSelfServiceSignUp'
                attributes              = @(@{ id = 'email'; displayName = 'Email Address'; userFlowAttributeType = 'builtIn'; dataType = 'string' })
                attributeCollectionPage = @{ views = @(@{ inputs = @($emailInput) }) }
            }
        }
    }
}
else {
    $flow = $flows[0]
    $included = @((Invoke-Graph -Method GET -Path "identity/authenticationEventsFlows/$($flow.id)/conditions/applications/includeApplications").value)
    if ($bffApp.appId -notin $included.appId -and $PSCmdlet.ShouldProcess($plan.UserFlow, 'Add the BFF to the user flow')) {
        $null = Invoke-Graph -Method POST -Path "identity/authenticationEventsFlows/$($flow.id)/conditions/applications/includeApplications" -Body @{
            '@odata.type' = '#microsoft.graph.authenticationConditionApplication'; appId = $bffApp.appId
        }
    }
}

# 6. The personas, their passwords in Key Vault, and their roles on the BFF and every API.
$roleIds = @{}
foreach ($role in $plan.Roles) { $roleIds[$role.Value] = $role.Id }
$resources = @(@{ Name = $plan.Bff.DisplayName; ServicePrincipal = $bffServicePrincipal }) + @($plan.Apis | ForEach-Object {
        @{ Name = $_.DisplayName; ServicePrincipal = $apiServicePrincipals[$_.Audience] }
    })

foreach ($persona in $plan.Personas) {
    $user = Get-GraphItem -Collection 'users' -Filter "identities/any(c:c/issuerAssignedId eq '$($persona.Email)' and c/issuer eq '$initialDomain')"
    $hasPassword = Test-VaultSecret -Name $persona.SecretName

    if ($null -eq $user) {
        if ($PSCmdlet.ShouldProcess($persona.Email, 'Create the persona with a generated password in Key Vault')) {
            $generated = Get-GeneratedPassword
            $user = Invoke-Graph -Method POST -Path 'users' -Body @{
                displayName      = $persona.DisplayName
                identities       = @(@{ signInType = 'emailAddress'; issuer = $initialDomain; issuerAssignedId = $persona.Email })
                passwordProfile  = (ConvertTo-PasswordProfile $generated)
                passwordPolicies = 'DisablePasswordExpiration'
            }
            Save-VaultSecret -Name $persona.SecretName -Value $generated
        }
        else {
            continue
        }
    }
    elseif (-not $hasPassword) {
        # The vault was recreated (teardown purges it): the old password is gone, so the persona gets a new one.
        if ($PSCmdlet.ShouldProcess($persona.Email, 'Reset the password and store it in Key Vault')) {
            $generated = Get-GeneratedPassword
            $null = Invoke-Graph -Method PATCH -Path "users/$($user.id)" -Body @{ passwordProfile = (ConvertTo-PasswordProfile $generated) }
            Save-VaultSecret -Name $persona.SecretName -Value $generated
        }
    }

    $assignments = @((Invoke-Graph -Method GET -Path "users/$($user.id)/appRoleAssignments").value)
    foreach ($resource in $resources) {
        $roleId = $roleIds[$persona.Role]
        $assigned = @($assignments | Where-Object { $_.resourceId -eq $resource.ServicePrincipal.id -and $_.appRoleId -eq $roleId })
        if ($assigned.Count -eq 0 -and $PSCmdlet.ShouldProcess("$($persona.Email) on $($resource.Name)", "Assign role $($persona.Role)")) {
            $null = Invoke-Graph -Method POST -Path "servicePrincipals/$($resource.ServicePrincipal.id)/appRoleAssignedTo" -Body @{
                principalId = $user.id; resourceId = $resource.ServicePrincipal.id; appRoleId = $roleId
            }
        }
    }
}

# 7. What the deployment and the services need, as the environment variables scripts/azure/deploy.sh reads. None of it
# is secret. The context APIs validate v2 tokens whose 'iss' is https://{tenant ID}.ciamlogin.com/{tenant ID}/v2.0, whose
# 'aud' is their API's client ID (CAREBRIDGE_<CONTEXT>_API_CLIENT_ID) and whose 'azp' is the BFF's client ID
# (docs/architecture/identity.md).
$deployment = [ordered]@{
    CAREBRIDGE_ENTRA_TENANT_ID    = $TenantId
    CAREBRIDGE_BFF_OIDC_AUTHORITY = "https://$subdomain.ciamlogin.com/$TenantId/v2.0"
    CAREBRIDGE_BFF_OIDC_CLIENT_ID = $bffApp.appId
}
foreach ($api in $plan.Apis) {
    $deployment[$api.ClientIdVariable] = $apiApps[$api.Audience].appId
}
$deployment.KeyVaultSecrets = @($ClientSecretName) + @($plan.Personas.SecretName)

[pscustomobject]$deployment | ConvertTo-Json -Depth 4
