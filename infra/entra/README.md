# Microsoft Entra External ID as code (#60)

`setup-entra.ps1` configures CareBridge in a Microsoft Entra External ID tenant, the identity provider of the Azure
environments (ADR-018 §2). Keycloak (`infra/keycloak`) stays the identity provider of `aspire run`. Both get their roles,
context audiences and personas from the same file, `infra/keycloak/carebridge-realm.json`, so the two cannot drift.
The architecture and token flows are in [docs/architecture/identity.md](../../docs/architecture/identity.md).

> **A reference, not deployed by this project.** CareBridge is never deployed to Azure, so this script has never run
> against a real external tenant, Microsoft Graph or Key Vault; that is out of scope. It is here so that someone can
> apply it to their own tenant, and it is verified without one on every pull request: PSScriptAnalyzer, `-PlanOnly`
> and input validation, and a run against in-memory fakes of Graph and Key Vault (see [Checking the
> script](#checking-the-script) and [docs/deployment/azure.md](../../docs/deployment/azure.md#how-it-is-verified-locally)).

## What it creates

| Object (external tenant) | Settings |
|---|---|
| One API app registration per context audience (`carebridge-care-management`, `carebridge-monitoring`, ...) | Identifier URI `api://{tenant ID}/{audience}`; v2 access tokens; delegated scope `access_as_user`; app roles `CareCoordinator`, `Clinician`, `OpsManager`, `Auditor`; enterprise application with **Assignment required** |
| The BFF's app registration, `CareBridge {env} BFF` | Confidential web client; redirect URIs `{BffUrl}/signin-oidc` and `{BffUrl}/signout-callback-oidc`; delegated `openid`, `profile`, `offline_access` and every API's `access_as_user`, consented for the tenant; the same four app roles (the ID token then carries the user's role); **Assignment required** |
| The BFF's client secret | Created with `addPassword` and written straight into the environment's Key Vault as `bff-oidc-client-secret` (180 days). Never printed, never on disk, never a deployment parameter |
| A user flow, `CareBridge {env} sign-in` | Email with password, self-service sign-up off, the BFF attached |
| The four personas (`cora`, `dr.lee`, `omar`, `ava`) | Local accounts that sign in with their synthetic `@example.com` address; a generated password (24 characters) in Key Vault as `persona-{name}-password`; their role assigned on the BFF and on every API |

Everything is matched by a stable key (app tags `carebridge-{env}-bff` and `carebridge-{env}-api-{audience}`, the
persona's sign-in address, the user flow's name), so a second run changes nothing, and one external tenant can hold
several environments. App role and scope IDs are derived from their names, so they are the same in every tenant. The
script never deletes anything (see "Removing a role or an audience").

Why the client secret is not a federated credential: Microsoft Entra accepts a managed identity as an application's
credential only when the identity and the app registration are in the same tenant. The BFF's managed identity lives in
the subscription's (workforce) tenant, its app registration in the external tenant. The secret therefore lives in Key
Vault, and the BFF's container app resolves it through a Key Vault reference with its own identity (ADR-018,
amendment of #60).

Why PowerShell with `Invoke-MgGraphRequest` rather than `az rest`: the script works in two tenants at once (Graph in
the external tenant, Key Vault in the workforce tenant), and `Connect-MgGraph` and `Connect-AzAccount` keep one session
each; PowerShell also gives `-WhatIf`/`-Confirm`, `SecureString` handling of the secrets, and PSScriptAnalyzer. Only
`Microsoft.Graph.Authentication` is used, with plain v1.0 REST calls, not the generated Graph cmdlets.

## One-time manual steps

These cannot be scripted, or should not be:

1. **Create the external tenant** in the Microsoft Entra admin center: *Entra ID > Overview > Manage tenants > Create >
   External* (Tenant Creator role on the subscription). Note its **tenant ID** and its initial domain
   (`{name}.onmicrosoft.com`). One external tenant can serve `dev` and `demo`.
2. **Create the environment's Key Vault** before anything else, so the script has somewhere to put the secrets:

   ```bash
   AZURE_SUBSCRIPTION_ID=... scripts/azure/deploy.sh dev --key-vault-only
   ```

   Its name (`cb-dev-kv-{suffix}`) is in the deployment output `keyvault_name` and in the portal.
3. **Give yourself Key Vault Secrets Officer** on that vault (the vault uses Azure RBAC, and the deployment gives people no
   data-plane role):

   ```bash
   az role assignment create --role "Key Vault Secrets Officer" \
     --assignee "$(az ad signed-in-user show --query id -o tsv)" \
     --scope "$(az keyvault show --name cb-dev-kv-xxxxxx --query id -o tsv)"
   ```

4. **Install the modules** (PowerShell 7.4 or later):

   ```powershell
   Install-Module Microsoft.Graph.Authentication, Az.Accounts, Az.KeyVault -Scope CurrentUser
   ```

5. **Consent to the script's Graph permissions** the first time `Connect-MgGraph` asks (as a Global Administrator or
   Privileged Role Administrator of the external tenant): `Application.ReadWrite.All`, `AppRoleAssignment.ReadWrite.All`,
   `DelegatedPermissionGrant.ReadWrite.All`, `User.ReadWrite.All`, `EventListener.ReadWrite.All`,
   `Organization.Read.All`. The script grants the BFF's own permissions itself (tenant-wide consent through
   `oauth2PermissionGrants`); if your tenant blocks that, select **Grant admin consent** on the BFF's *API permissions*
   page instead.

## Running it

```powershell
Connect-AzAccount -Tenant <workforce tenant ID>          # the subscription's tenant, for Key Vault

# What it would change, without changing anything (reads Graph and Key Vault):
./infra/entra/setup-entra.ps1 -TenantId <external tenant ID> -Environment dev `
  -SubscriptionId <subscription ID> -KeyVaultName cb-dev-kv-xxxxxx -WhatIf

# First run, before the BFF exists (no redirect URIs yet):
./infra/entra/setup-entra.ps1 -TenantId <external tenant ID> -Environment dev `
  -SubscriptionId <subscription ID> -KeyVaultName cb-dev-kv-xxxxxx
```

It signs in to Graph in the external tenant (browser) and prints the values the deployment needs, none of them secret,
named as the environment variables `scripts/azure/deploy.sh` reads:

```json
{
  "CAREBRIDGE_ENTRA_TENANT_ID": "...",
  "CAREBRIDGE_BFF_OIDC_AUTHORITY": "https://{name}.ciamlogin.com/{tenant ID}/v2.0",
  "CAREBRIDGE_BFF_OIDC_CLIENT_ID": "...",
  "CAREBRIDGE_CARE_MANAGEMENT_API_CLIENT_ID": "...",
  "CAREBRIDGE_MONITORING_API_CLIENT_ID": "...",
  "CAREBRIDGE_COORDINATION_API_CLIENT_ID": "...",
  "CAREBRIDGE_NOTIFICATIONS_API_CLIENT_ID": "...",
  "CAREBRIDGE_AUDIT_API_CLIENT_ID": "...",
  "CAREBRIDGE_INSIGHTS_API_CLIENT_ID": "...",
  "...": "one CAREBRIDGE_<CONTEXT>_API_CLIENT_ID per context audience",
  "KeyVaultSecrets": [ "bff-oidc-client-secret", "persona-cora-password", "..." ]
}
```

The BFF signs in with the authority and its client ID. Each context API accepts only v2 tokens whose `iss` is
`https://{tenant ID}.ciamlogin.com/{tenant ID}/v2.0`, whose `aud` is its own client ID (`CAREBRIDGE_<CONTEXT>_API_CLIENT_ID`,
the AppHost parameter `<context>-api-client-id`) and whose `azp` is the BFF's client ID, and takes its permissions from
the app roles in `roles` (#203, [what the context APIs validate](../../docs/architecture/identity.md#what-the-context-apis-validate)).
`deploy.sh` requires the client IDs of the contexts the AppHost has (today `CAREBRIDGE_CARE_MANAGEMENT_API_CLIENT_ID`,
`CAREBRIDGE_MONITORING_API_CLIENT_ID`, `CAREBRIDGE_COORDINATION_API_CLIENT_ID`, `CAREBRIDGE_NOTIFICATIONS_API_CLIENT_ID`,
`CAREBRIDGE_AUDIT_API_CLIENT_ID` and `CAREBRIDGE_INSIGHTS_API_CLIENT_ID`); the others are printed already, for the
contexts still to come.

Then deploy with those values (`scripts/azure/deploy.sh dev`, see docs/deployment/azure.md), and **run the script again
with the BFF's URL** so that Entra accepts its redirects:

```powershell
./infra/entra/setup-entra.ps1 ... -BffUrl https://bff.<default domain of the Container Apps environment>
```

The persona passwords are in Key Vault (`az keyvault secret show --vault-name cb-dev-kv-xxxxxx --name persona-cora-password`).

`-PlanOnly` prints the desired state from the realm file without signing in anywhere; `-RotateClientSecret` creates a new
client secret and replaces the one in Key Vault (the previous one stays valid until the BFF has picked up the new
version, older ones are removed). After a teardown (which purges the vault) the next run creates a new client secret
and resets the personas' passwords, because their secrets are gone.

## Checking the script

[`scripts/ci/verify-entra-setup.ps1`](../../scripts/ci/verify-entra-setup.ps1) checks the script without a tenant, a
subscription or a network call; the `azure-infra` CI job runs it on every pull request:

| Check | What it proves |
|---|---|
| `-Check Analyzer` | PSScriptAnalyzer (pinned to an exact version in the script) reports nothing for `infra/entra` with [`PSScriptAnalyzerSettings.psd1`](PSScriptAnalyzerSettings.psd1): every default rule at every severity, plus formatting and PowerShell 7.4 compatibility |
| `-Check Plan` | `-PlanOnly` derives six APIs (with the deployment variable of each API's client ID), four roles, four personas, their Key Vault secret names and the redirect URIs from the realm file; a tenant ID that is not a GUID, an `http://` or path-carrying BFF URL, an environment name with capitals and a too-short vault name are rejected before anything runs |
| `-Check Fake` | [`tests/Test-SetupEntra.ps1`](tests/Test-SetupEntra.ps1) runs the script against in-memory fakes of Microsoft Graph and Key Vault ([`tests/EntraFakes.psm1`](tests/EntraFakes.psm1)), which fail on any request they do not know: a first run creates everything (7 app registrations, 7 enterprise apps with assignment required, consent, the user flow, 4 personas with 28 role assignments, 5 secrets in the vault) and prints no secret, but the BFF's and the APIs' client IDs; a second run changes nothing; after the vault is recreated a new client secret is stored and the persona passwords are reset; `-RotateClientSecret` keeps the newest previous secret and removes older ones; `-WhatIf` writes nothing |

What the fakes cannot prove: that Microsoft Graph accepts these exact request bodies (the user flow in particular), the
Graph permissions the script asks for, and the claims Entra issues. Those need a real external tenant, which this
project does not use.

The .NET SDK image ships PowerShell 7 for both amd64 and arm64 (the `mcr.microsoft.com/powershell` image has no arm64
build), so this runs the same checks on any machine with Docker:

```bash
docker run --rm -v "$PWD:/work:ro" -w /work mcr.microsoft.com/dotnet/sdk:10.0 \
  pwsh -NoProfile -File scripts/ci/verify-entra-setup.ps1
```

## Device simulator (not created)

The local realm has two machine clients. The first is `carebridge-device-simulator` (#73, [`tools/DeviceSimulator`](../../tools/DeviceSimulator/README.md)),
which records readings through the monitoring API with the client credentials grant. Its service account holds the
client role `Observations.Ingest` of `carebridge-monitoring`, and the code maps that role to `observations.record` only
(`ApplicationRolePermissions`). The simulator is a local demo tool: the AppHost does not publish it, and this script does
not create its Entra counterpart. It skips the realm's service account user (`serviceAccountClientId`) when it reads the
personas. To run the simulator against an Entra External ID tenant, create the counterpart by hand:

1. **An app role on the monitoring API.** On the `carebridge-monitoring` API app registration, add an app role with value
   `Observations.Ingest`, allowed member type **Applications** only, and a description such as "Records readings through
   the monitoring API". The value must match exactly: the context API reads it from the `roles` claim. The persona roles
   stay user-only.
2. **An app registration for the simulator,** for example `CareBridge {env} device simulator`: no redirect URI, no
   delegated permission. Give it a credential: a certificate (preferred) or a client secret kept in Key Vault, never in a
   deployment parameter or a file. In Azure a workload identity federated credential is the better choice when the
   simulator runs as a container app with a managed identity in the same tenant; it does not, for the reason given above
   for the BFF.
3. **The application permission.** Under *API permissions*, add `carebridge-monitoring` > *Application permissions* >
   `Observations.Ingest`, and select **Grant admin consent** (an Application Administrator or Global Administrator). The
   grant is an app role assignment of the simulator's service principal on the API's.
4. **The token request.** The simulator asks for `scope=api://{tenant ID}/carebridge-monitoring/.default` with the client
   credentials grant. Entra then issues a v2 token with `aud` the API's client ID, `azp` the simulator's client ID and
   `roles` `["Observations.Ingest"]`. Set `CareBridge__ClientCredentials__Scope` to that value; Keycloak needs no scope,
   because the audience is a default client scope of its client.
5. **Trust on the monitoring API.** Add the simulator's client ID to `CareBridge:Security:MachineClients` of the
   monitoring container app. The security building block then accepts its tokens besides the BFF's, as long as they
   carry application roles only.

Check the current Microsoft Entra External ID pricing first: machine-to-machine (client credentials) tokens in external
tenants are billed as an add-on. That is one more reason it stays manual and out of the default environment.

## Synthetic data generator

The local realm's second machine client is `carebridge-synthetic-data` (#99,
[`tools/SyntheticData`](../../tools/SyntheticData/README.md)), the identity of the demo reset. Unlike the simulator, the
AppHost publishes it: the Container Apps job `demo-reset` needs an app registration in the external tenant. Its client ID
is the deployment parameter `synthetic-data-client-id` (`CAREBRIDGE_SYNTHETIC_DATA_CLIENT_ID`), and its client secret is
the Key Vault secret `synthetic-data-client-secret`. This script does not create it (it skips the realm's service account
users), so a deployment needs these steps by hand, as for the simulator above:

1. **An app role on three APIs.** On the `carebridge-care-management`, `carebridge-monitoring` and
   `carebridge-coordination` API app registrations, add an app role with value `SyntheticData.Generate`, allowed member
   type **Applications** only. The code maps it to the permissions of the realm's client role of the same name
   (`ApplicationRolePermissions`).
2. **An app registration for the generator,** for example `CareBridge {env} synthetic data`: no redirect URI, no
   delegated permission, and a client secret. Write the secret straight into the environment's vault, never into a file
   that stays, a parameter or a repository:

   ```bash
   az keyvault secret set --vault-name <cb-dev-kv-...> --name synthetic-data-client-secret --file <file> --encoding utf-8
   ```

   `spin-up.sh` stops with exit status 3 while the secret is missing; the full deployment would fail at the job's module.
3. **The application permissions.** Add `SyntheticData.Generate` of each of the three APIs under *Application
   permissions*, and grant admin consent.
4. **The deployment parameter.** Set `CAREBRIDGE_SYNTHETIC_DATA_CLIENT_ID` (a GitHub environment variable for
   `deploy.yml` and `spin-up.yml`) to the registration's client ID. The AppHost passes it to the job and to the three APIs'
   `CareBridge:Security:MachineClients`. It also sets the job's scopes, `api://{tenant ID}/carebridge-<context>/.default`.

The pricing note above applies too: every reset requests three client credentials tokens.

## Removing a role or an audience

The script only adds and updates. Entra refuses to remove an enabled app role or scope, so to retire one: disable it
(`isEnabled: false`) on the app registrations, remove its assignments, then delete it, in the admin center or with Graph.
A context that is dropped from the realm file leaves its API app registration behind; delete it by hand.
