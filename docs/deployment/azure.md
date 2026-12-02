# Azure Landing Zone

**Document type:** Deployment reference
**Status:** Living document. The Bicep is generated and validated in CI; **no environment has been deployed yet** (see [What is not verified yet](#what-is-not-verified-yet)).
**Last updated:** 2026-12-02
**Related:** [ADR-017](../decisions/017-azure-container-apps-hosting.md) (hosting, environments, cost), [ADR-018](../decisions/018-identity-oidc-bff.md) (identity), [#57](https://github.com/artemsemdev/CareBridge/issues/57)

---

CareBridge v2 runs in Azure Container Apps. The Azure resources of an environment are modeled in the Aspire AppHost
(`src/AppHost/CareBridge.AppHost`), next to the local resources they replace. `aspire publish` turns that model into
Bicep, which is committed under [`infra/azure`](../../infra/azure) for the `dev` environment and checked for drift in
CI. `aspire deploy` provisions an environment from the same model. Nothing in this setup is written or changed by hand
in the portal.

## Local and Azure from one AppHost

The AppHost has two execution modes, and the landing zone exists in only one of them:

| | `aspire run` (local, tests) | `aspire publish` / `aspire deploy` |
|---|---|---|
| PostgreSQL | `postgres:18` container (`RunAsContainer`) | Azure Database for PostgreSQL Flexible Server, one database per context |
| Service Bus | Service Bus emulator (`RunAsEmulator`) | Service Bus namespace, Standard, same topics and subscriptions |
| Compute | Processes and containers started by Aspire | One container app per v2 project, in a Container Apps environment |
| Key Vault, Log Analytics, Application Insights, budget | Not added | Added |
| Legacy v0.6 stack, Keycloak, Mailpit | Started as before | Excluded from the deployment |

`AddCareBridgeAzureLandingZone` and `ExcludeFromAzure` (in `AzureLandingZoneExtensions.cs`) return immediately in run
mode, and `RunAsContainer`/`RunAsEmulator` replace the Azure resources with their local stand-ins, so a local run
starts the same containers as before and never contacts Azure. `AppHostRunModeModelTests` in
`tests/CareBridge.AppHost.Tests` guards this.

### What is deployed, and what is not

Only v2 workloads go to Azure. During the strangler phase the legacy v0.6 services keep running **locally only**,
on SQL Server and RabbitMQ, until each is deleted at its context's cutover (rewrite plan §4, ADR-013). The rewrite plan
deploys the v2 walking skeleton (BFF, identity, SPA shell) to Azure dev in M2, not the legacy stack, and porting
SQL Server and RabbitMQ to Azure would cost money for code that is being deleted. `ExcludeFromAzure` therefore
excludes every resource whose name starts with `legacy-`, plus:

- `keycloak`: in Azure, Microsoft Entra External ID is the identity provider (ADR-018, #60);
- `mailpit`: a local SMTP inbox only.

The first v2 projects are the BFF and its migrator (#49); contexts follow from M3. Each project in the AppHost appears
in the generated Bicep with its own container app and managed identity, and the drift check makes that change visible
in the pull request. The v2 SPA (`web`) is not deployed on its own: the BFF consumes it with
`PublishWithContainerFiles`, so Aspire builds it (`pnpm build`) and copies the output into the BFF's image under
`wwwroot`, and the BFF serves it from its own origin (ADR-018 §1).

### The BFF in Azure (#49)

| Resource | What is generated | Notes |
|---|---|---|
| `bff` | Container app with **external** ingress (the only one), its identity `cb-<env>-id-bff`, and a PostgreSQL role for it (`bff-roles-postgres/`) | Container Apps terminates TLS; the BFF trusts the forwarded headers (`ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`) for the cookie's `Secure` flag and the redirect URI. Aspire turns on the platform's Data Protection setting (`autoConfigureDataProtection`); the BFF still keeps its key ring in its database, so all replicas share it |
| `bff-db` | Database `bff` on the server | Sessions and the Data Protection key ring |
| `bff-migrator` | Container app with no ingress, its identity and PostgreSQL role | Applies the BFF's migrations and exits. #59 turns the migrators into Container Apps jobs |

The BFF's identity provider in Azure is Microsoft Entra External ID (ADR-018 §2), configured through two parameters
(below). The legacy routes and the Vite dev-server proxy exist in run mode only, so the published BFF routes to the v2
contexts and serves the SPA build, nothing else.

## Topology

```mermaid
graph TB
    subgraph sub["Subscription"]
        subgraph rg["Resource group cb-&lt;env&gt;-rg"]
            subgraph cae["Container Apps environment cb-&lt;env&gt;-cae (Consumption)"]
                apps["Container apps and jobs<br/>(BFF #49, contexts M3+, migration jobs #59)"]
                dash["Aspire dashboard component"]
            end
            acr["Container registry cbenvcrxxxxxx (Basic)"]
            idpull["Identity cb-&lt;env&gt;-id-aca (AcrPull)"]
            idapp["Identity per app cb-&lt;env&gt;-id-&lt;app&gt;"]
            pg[("PostgreSQL Flexible Server cb-&lt;env&gt;-psql-xxxxxx<br/>B1ms, PostgreSQL 18, Entra auth only")]
            sb["Service Bus cb-&lt;env&gt;-sbns-xxxxxx<br/>Standard, local auth disabled"]
            kv["Key Vault cb-&lt;env&gt;-kv-xxxxxx<br/>Standard, RBAC"]
            law["Log Analytics cb-&lt;env&gt;-log"]
            appi["Application Insights cb-&lt;env&gt;-appi"]
            budget["Budget cb-&lt;env&gt;-budget"]
        end
    end
    idpull --> acr
    apps --> idapp
    idapp -->|Entra admin / data roles| pg
    idapp -->|Azure Service Bus Data Owner| sb
    cae -->|logs| law
    appi -->|workspace-based| law
```

| Aspire resource | Azure resource | Configuration | Bicep module |
|---|---|---|---|
| `aca` | Container Apps managed environment, its user-assigned identity, Container Registry (`aca-acr`) | Consumption workload profile only, logs to `logs`, Aspire dashboard component on, registry Basic with the identity as `AcrPull` (no admin user) | `aca/`, `aca-acr/` |
| `postgres` | Azure Database for PostgreSQL Flexible Server | Burstable `Standard_B1ms`, PostgreSQL 18, 32 GiB, 7-day backups, no HA, no geo-redundancy, **Microsoft Entra authentication only** (password authentication disabled), firewall rule "Allow Azure services" | `postgres/` |
| `<context>-db` | Database on that server | One per context, added by `AddCareBridgeContext` | `postgres/` |
| `messaging` | Service Bus namespace | Standard (topics and subscriptions), local (SAS) authentication disabled. Topics and subscriptions come from `AddCareBridgeIntegrationEvent`, the same declaration that configures the emulator | `messaging/` |
| `keyvault` | Key Vault | Standard, RBAC authorization, 7-day soft delete, purge protection off | `keyvault/` |
| `logs` | Log Analytics workspace | PerGB2018, 30-day retention, daily cap 0.5 GB | `logs/` |
| `appinsights` | Application Insights | Workspace-based on `logs` | `appinsights/` |
| `budget` | Consumption budget on the resource group | Monthly, alerts at 50, 80 and 100 % of actual and 100 % of forecast spend | `budget/` (hand-written `src/AppHost/CareBridge.AppHost/azure/budget.bicep`) |
| each v2 project | Container app (or job) and user-assigned identity | Generated by Aspire per project, with least-privilege role assignments for what the project references | `<name>/`, `<name>-identity/`, `<name>-roles-*/` |

The resource group itself is created by `main.bicep` (`targetScope = 'subscription'`) and carries the same tags.

## Naming and tags

Names follow `cb-<env>-<type>`, where `<type>` is the
[Cloud Adoption Framework abbreviation](https://learn.microsoft.com/azure/cloud-adoption-framework/ready/azure-best-practices/resource-abbreviations).
Resources whose names must be globally unique get a six-character suffix, `take(uniqueString(resourceGroup().id), 6)`,
which is stable for a resource group and differs between subscriptions. `AzureNamingConvention.cs` applies the
convention as an Azure.Provisioning infrastructure resolver, so it also covers the resources Aspire adds on its own
(registry, identities).

| Resource | Pattern | `dev` example | Limit |
|---|---|---|---|
| Resource group | `cb-<env>-rg` | `cb-dev-rg` | 90 |
| Container Apps environment | `cb-<env>-cae` | `cb-dev-cae` | 60 |
| Container registry | `cb<env>cr<suffix>` (letters and digits only) | `cbdevcr4f7k2m` | 5-50, global |
| Managed identity | `cb-<env>-id-<aspire resource>` | `cb-dev-id-aca`, `cb-dev-id-bff` | 128 |
| PostgreSQL server | `cb-<env>-psql-<suffix>` | `cb-dev-psql-4f7k2m` | 63, global |
| Service Bus namespace | `cb-<env>-sbns-<suffix>` | `cb-dev-sbns-4f7k2m` | 50, global |
| Key Vault | `cb-<env>-kv-<suffix>` | `cb-dev-kv-4f7k2m` | 24, global |
| Log Analytics workspace | `cb-<env>-log` | `cb-dev-log` | 63 |
| Application Insights | `cb-<env>-appi` | `cb-dev-appi` | 255 |
| Budget | `cb-<env>-budget` | `cb-dev-budget` | 63 |
| Container app | the Aspire resource name | `bff`, `care-management` | 32 |

`<env>` is the lowercased Aspire environment (`--environment`): 2-8 lowercase letters or digits, so the Key Vault name
stays within 24 characters. Publishing without `--environment` (Aspire's default is `Production`) fails on purpose
with a message that names the option.

Every resource, and the resource group, has these tags (in addition to Aspire's `aspire-resource-name`):

| Tag | Value | Source |
|---|---|---|
| `app` | `carebridge` | Fixed |
| `env` | `dev`, `demo` | `--environment` |
| `owner` | `artemsemdev` | `AzureLandingZone:Owner` in the AppHost's `appsettings.json` |
| `cost-center` | `carebridge-portfolio` | `AzureLandingZone:CostCenter` |

The teardown script finds soft-deleted Key Vaults by the `app` and `env` tags.

## Parameters and settings

Secrets are never values in the Bicep: values that differ per deployment are Bicep parameters, and the landing zone
itself has no secret (PostgreSQL and Service Bus use Microsoft Entra ID only, so there is no administrator password).
The only secret today is the BFF's OIDC client secret, a `@secure()` parameter of `bff/bff.bicep`.

| Setting | Where it is set | Default | Notes |
|---|---|---|---|
| `Azure__SubscriptionId` | Environment (`AZURE_SUBSCRIPTION_ID` for `deploy.sh`) | none, required | Aspire's deployment setting |
| `Azure__Location` | Environment (`AZURE_LOCATION`) | `eastus` | Set by the AppHost when not configured; also the `location` parameter of `main.bicep` |
| `Azure__ResourceGroup` | Environment (`AZURE_RESOURCE_GROUP`) | `cb-<env>-rg` | Set by the AppHost when not configured; `resourceGroupName` parameter of `main.bicep` |
| `budget-monthly-usd` | Aspire parameter, `Parameters__budget-monthly-usd` (`CAREBRIDGE_BUDGET_MONTHLY_USD`) | `50` | Whole US dollars; the default is published into `main.bicep` |
| `budget-alert-email` | Aspire parameter, `Parameters__budget-alert-email` (`CAREBRIDGE_BUDGET_ALERT_EMAIL`) | none, required | Not a secret, but personal, so it is never committed |
| `bff-oidc-authority` | Aspire parameter, `Parameters__bff-oidc-authority` (`CAREBRIDGE_BFF_OIDC_AUTHORITY`) | none, required | The BFF's OIDC authority (the Entra External ID tenant); `Bff__Authority` in the container app |
| `bff-oidc-client-secret` | Secret Aspire parameter, `Parameters__bff-oidc-client-secret`, read from the environment (`deploy.sh` does not pass it on a command line) | none, required | Becomes the container app secret `bff--clientsecret`, never a Bicep value; #60 replaces it with a credential that needs no secret |
| `AzureLandingZone:Owner`, `:CostCenter` | `src/AppHost/CareBridge.AppHost/appsettings.json` | see above | Baked into the generated tags |
| `AzureLandingZone:LogDailyCapGb` | same | `0.5` | Log Analytics daily ingestion cap |

`principalId` in `main.bicep` is filled in by `aspire deploy` with the deploying identity.

Parameter names contain hyphens, which shell variables cannot; `scripts/azure/deploy.sh` passes them with `env`, and in
GitHub Actions they can be set directly in the step's `env:` map (#59).

## Generated Bicep

```text
infra/azure/
  main.bicep              subscription scope: resource group + one module per resource
  aca/ aca-acr/           Container Apps environment, its identity and the registry
  postgres/ messaging/    PostgreSQL Flexible Server, Service Bus namespace
  keyvault/ logs/ appinsights/ budget/
  bff/ bff-identity/ bff-roles-postgres/                              the BFF (#49)
  bff-migrator/ bff-migrator-identity/ bff-migrator-roles-postgres/   its migrator
  README.md               hand-written: do not edit the rest
```

Regenerate after any AppHost change that affects Azure:

```bash
scripts/ci/verify-azure-infra.sh --update   # runs aspire publish --environment dev into infra/azure, then lints it
git diff -- infra/azure                     # review, then commit with the AppHost change
```

### Drift check

`scripts/ci/verify-azure-infra.sh` (CI job `azure-infra`) runs `aspire publish --environment dev` into a temporary
folder, compares it with `infra/azure` (`diff -ru`, `README.md` excluded) and fails with the diff and the command above
when they differ. It then runs `bicep build` on `main.bicep` and `bicep lint` on every file with the Bicep CLI pinned
in the script (0.49.2, verified against the release's SHA-256). Any diagnostic fails the check except the ones listed
in the script's `known_diagnostics`; today those are `no-unused-params` warnings in Aspire-generated code:
`userPrincipalId` in `aca/aca.bicep` (declared for the Azure Developer CLI), the environment's default domain in every
container app module (used only when an app references another app's endpoint) and `location` in every PostgreSQL
role module (which creates a database role, not a regional resource). Publishing needs no Azure
login, so the job runs without credentials and on pull requests from forks.

Aspire 17 also has a built-in `aspire do publish-and-diff` step (`WithOutputDiffing`). It is experimental
(`ASPIREPIPELINES005`) and compares the output folder before and after regenerating it in place; the script keeps the
checkout untouched, prints a reviewable diff and adds the Bicep lint, so CareBridge uses the script.

## Deploy

```bash
az login                                      # or azure/login with OIDC in CI (#59)
export AZURE_SUBSCRIPTION_ID=<subscription-id>
export CAREBRIDGE_BUDGET_ALERT_EMAIL=<address>
export CAREBRIDGE_BFF_OIDC_AUTHORITY=<authority URL>
# and the BFF's client secret as Parameters__bff-oidc-client-secret in the environment (in CI: the step's env: map)
scripts/azure/deploy.sh dev                   # wraps: aspire deploy --environment dev
scripts/azure/deploy.sh dev --dry-run         # checks the inputs and prints the command only
```

The signed-in identity needs **Owner** (or Contributor plus User Access Administrator) on the subscription:
`aspire deploy` creates the resource group, the resources and the role assignments of the managed identities. Docker
must be running once the AppHost has projects, because `aspire deploy` builds and pushes their images to the registry.
`aspire deploy --environment demo` (or `deploy.sh demo`) creates the second environment from the same AppHost with
`demo` names and tags; its Bicep is generated at deploy time and not committed.

## Tear down

```bash
scripts/azure/teardown.sh dev --dry-run       # lists what would be deleted
scripts/azure/teardown.sh dev                 # asks you to type the resource group name
scripts/azure/teardown.sh dev --yes           # no prompt (CI)
```

The script (Azure CLI) deletes, in this order: the budget; the Log Analytics workspace with `--force`, so it is not
kept recoverable for 14 days and silently restored with its old data when the environment is recreated; the resource
group with everything in it; and then **purges** every soft-deleted Key Vault tagged `app=carebridge`, `env=<env>`, so
the vault and its secrets are really gone. PostgreSQL keeps a deleted server's backups for five days at no charge;
there is nothing to purge. The data is synthetic and reseeded, so nothing of value is lost (ADR-010, ADR-013).

## What is not verified yet

No Azure subscription was available when this landing zone was built (#57), so it is validated only as far as
possible without one:

| Verified | Not verified until a subscription exists |
|---|---|
| `aspire publish --environment dev` generates the Bicep, deterministically | `aspire deploy --environment dev` creating the environment from scratch (#57 acceptance criterion) |
| `bicep build` and `bicep lint` are clean apart from the documented Aspire warning | `scripts/azure/teardown.sh` removing it cleanly (#57 acceptance criterion) |
| The drift check fails on a manual edit of `infra/azure` | ARM validation (`what-if`): quotas, PostgreSQL 18 and B1ms availability in the region and zone, name collisions |
| `aspire run` and the AppHost smoke test are unchanged | The budget's `startDate` handling on redeploys in a later month, and how budgets behave on a resource group with no spend history |
| Topics, subscriptions and per-context databases are emitted when declared (checked with a throwaway context) | The Aspire dashboard component's cost and access in ACA |
| `deploy.sh`/`teardown.sh` pass shellcheck; their argument handling and the order of the `az` calls were exercised with a fake `az` | Permissions of the deploying identity, the real `az` responses |

## Security notes

- **No passwords.** PostgreSQL has password authentication disabled and Service Bus has SAS keys disabled; apps use
  their managed identities (`DefaultAzureCredential`). Aspire makes an app's identity a PostgreSQL Entra administrator
  when the app references the server; narrowing that to per-database roles is #60.
- **Until the first app exists, nobody can sign in to PostgreSQL**: the server has no Entra administrator. #60 adds an
  administrator group for operators.
- **Network.** The PostgreSQL firewall rule "Allow Azure services" (`0.0.0.0`) is Aspire's default for public access;
  combined with Entra-only authentication it is acceptable for `dev` and `demo`. Private endpoints would add a fixed
  monthly cost per endpoint and the ACA management charge (ADR-017).
- **Key Vault** uses RBAC; no access policies. Purge protection is off so that teardown can free the name; turn it on
  for anything that is not throwaway.

## Follow-up issues

| Issue | What it adds on top of this landing zone |
|---|---|
| [#58](https://github.com/artemsemdev/CareBridge/issues/58) | Done: container images (SDK container publishing, chiseled, non-root, SBOM, provenance), including the BFF image with the SPA build in `wwwroot`, pushed to GHCR. Pushing them to this landing zone's registry is part of #59 ([container images](container-images.md#azure-container-registry-59)) |
| [#59](https://github.com/artemsemdev/CareBridge/issues/59) | `deploy.yml`: GitHub OIDC, `aspire deploy` per environment, migrators as ACA jobs (`PublishAsAzureContainerAppJob`), post-deploy smoke tests |
| [#60](https://github.com/artemsemdev/CareBridge/issues/60) | Entra connection to PostgreSQL in the data building block, operator administrator group, Key Vault references, Entra External ID |
| [#97](https://github.com/artemsemdev/CareBridge/issues/97) | Scale-to-zero review, PostgreSQL stop schedule, `teardown.yml` and `spin-up.yml` around the scripts here |
| [#116](https://github.com/artemsemdev/CareBridge/issues/116) | Kubernetes (stretch): `deploy/kubernetes` from the Aspire Kubernetes integration |
