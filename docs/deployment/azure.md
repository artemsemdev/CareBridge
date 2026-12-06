# Azure Landing Zone

**Document type:** Deployment reference
**Status:** Living document. The Bicep is generated and validated in CI. **This project does not deploy it**: the templates, the deploy workflow and the scripts are a reference for anyone who wants to apply CareBridge to their own subscription (see [A reference, not a deployment](#a-reference-not-a-deployment) and [How it is verified locally](#how-it-is-verified-locally)).
**Last updated:** 2026-12-06
**Related:** [ADR-017](../decisions/017-azure-container-apps-hosting.md) (hosting, environments, cost), [ADR-018](../decisions/018-identity-oidc-bff.md) (identity), [Identity and Access](../architecture/identity.md) (managed identities, Key Vault, Entra External ID), [#57](https://github.com/artemsemdev/CareBridge/issues/57), [#60](https://github.com/artemsemdev/CareBridge/issues/60)

---

CareBridge v2 runs in Azure Container Apps. The Azure resources of an environment are modeled in the Aspire AppHost
(`src/AppHost/CareBridge.AppHost`), next to the local resources they replace. `aspire publish` turns that model into
Bicep, which is committed under [`infra/azure`](../../infra/azure) for the `dev` environment and checked for drift in
CI. `aspire deploy` provisions an environment from the same model. Nothing in this setup is written or changed by hand
in the portal.

## A reference, not a deployment

CareBridge is a portfolio reference implementation and is **never deployed to Azure** from this repository. What this
page describes is provided so that someone else can apply it to their own subscription and tenant:

- the Aspire-generated Bicep in [`infra/azure`](../../infra/azure);
- the deploy workflow [`.github/workflows/deploy.yml`](../../.github/workflows/deploy.yml), which stays inert here: its
  `config` job skips the deployment because the repository's Azure variables are not set, and they never will be. In a
  fork or copy, setting them turns it on ([one-time setup](ci-cd.md#one-time-setup));
- the scripts in [`scripts/azure`](../../scripts/azure) (deploy, migration jobs, revisions and rollback, post-deployment
  smoke, teardown) and [`infra/entra`](../../infra/entra/README.md) (Microsoft Entra External ID).

Everything that can be checked without a subscription is checked locally and on every pull request, with Docker and
fakes ([How it is verified locally](#how-it-is-verified-locally)). What only a real subscription could show is listed as
out of scope in [Not verified against real Azure](#not-verified-against-real-azure).

## Local and Azure from one AppHost

The AppHost has two execution modes, and the landing zone exists in only one of them:

| | `aspire run` (local, tests) | `aspire publish` / `aspire deploy` |
|---|---|---|
| PostgreSQL | `postgres:18` container (`RunAsContainer`) | Azure Database for PostgreSQL Flexible Server, one database per context |
| Service Bus | Service Bus emulator (`RunAsEmulator`) | Service Bus namespace, Standard, same topics and subscriptions |
| Compute | Processes and containers started by Aspire | One container app per v2 project, in a Container Apps environment |
| Key Vault, Log Analytics, Application Insights, budget | Not added | Added |
| Azure Monitor export, SLO alerts, availability test, workbook (#96) | Not added: telemetry goes to the Aspire dashboard only | Added: every container app gets `APPLICATIONINSIGHTS_CONNECTION_STRING` and exports with the Azure Monitor exporter |
| Scale rules, PostgreSQL stop schedule (#97) | Not added: every process runs while the AppHost runs | Added: the context APIs scale to zero, the BFF keeps one replica, Logic Apps can stop PostgreSQL outside demo hours ([cost guardrails](#cost-guardrails-97)) |
| Keycloak, Mailpit | Started as before | Excluded from the deployment |

`AddCareBridgeAzureLandingZone` and `ExcludeFromAzure` (in `AzureLandingZoneExtensions.cs`) return immediately in run
mode, and `RunAsContainer`/`RunAsEmulator` replace the Azure resources with their local stand-ins, so a local run
starts the same containers as before and never contacts Azure. `AppHostRunModeModelTests` in
`tests/CareBridge.AppHost.Tests` guards this.

### What is deployed, and what is not

Only v2 workloads go to Azure. During the strangler phase the legacy v0.6 services ran **locally only**, on RabbitMQ
(and SQL Server until the coordination cutover, #83), and were never part of the landing zone: porting SQL Server and
RabbitMQ to Azure would have added cost for code that was being deleted. They are all gone since the last cutover (#89,
rewrite plan §4, ADR-013). `ExcludeFromAzure` excludes the local-only resources:

- `keycloak`: in Azure, Microsoft Entra External ID is the identity provider (ADR-018, #60);
- `mailpit`: a local SMTP inbox only. In Azure the notifications context (#80) sends e-mail through Azure Communication
  Services instead (`notifications-email` below).

The first v2 projects are the BFF and its migrator (#49); contexts follow from M3. Each project in the AppHost appears
in the generated Bicep with its own container app and managed identity, and the drift check makes that change visible
in the pull request. The v2 SPA (`web`) is not deployed on its own: the BFF consumes it with
`PublishWithContainerFiles`, so Aspire builds it (`pnpm build`) and copies the output into the BFF's image under
`wwwroot`, and the BFF serves it from its own origin (ADR-018 §1).

### The BFF in Azure (#49)

| Resource | What is generated | Notes |
|---|---|---|
| `bff` | Container app with **external** ingress (the only one), in multiple-revision mode so that a failed deployment can move the traffic back to the previous revision (#59), its identity `cb-<env>-id-bff`, and a PostgreSQL role for it (`bff-roles-postgres/`) | Container Apps terminates TLS; the BFF trusts the forwarded headers (`ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`) for the cookie's `Secure` flag and the redirect URI. The BFF keeps its Data Protection key ring in its database, wrapped with the Key Vault key `bff-dataprotection`, and Aspire's platform setting `autoConfigureDataProtection` is removed so there is only one key ring (#60). Its client secret is a Key Vault reference (`bff-roles-keyvault/`: Key Vault Secrets User and Crypto Service Encryption User) |
| `bff-db` | Database `bff` on the server | Sessions and the Data Protection key ring |
| `bff-migrator` | Container Apps **job** (manual trigger, one replica, no retry, 15-minute timeout), its identity and PostgreSQL role | Applies the BFF's migrations and exits. The deploy workflow starts it and waits for it before the BFF gets a new revision (#59, [deploy workflow](ci-cd.md#deploy-workflow)) |

The BFF's identity provider in Azure is Microsoft Entra External ID (ADR-018 §2), configured by
[`infra/entra/setup-entra.ps1`](../../infra/entra/README.md) and three non-secret parameters (below); the client secret
never goes through the deployment ([Identity and Access](../architecture/identity.md)). The Vite dev-server proxy exists in run mode only, so the published BFF routes to the v2
contexts and serves the SPA build, nothing else.

### The contexts in Azure (M3)

Each context from `AddCareBridgeContext` gets the same shape as the BFF, with **internal** ingress: a container app in
multiple-revision mode, its database on the server, a migration job, and one managed identity each for the app and the
job with their PostgreSQL roles. `WithCareBridgeMessaging` adds *Azure Service Bus Data Sender* and *Data Receiver* on
the namespace (`<context>-roles-messaging/`). Care Management (#63) is the first: `care-management`,
`care-management-db` (database `care_management`) and `care-management-migrator`, and the BFF routes
`/api/care-management/...` to it. Monitoring (#69) follows with `monitoring`, `monitoring-db` (database
`monitoring`) and `monitoring-migrator`, routed as `/api/monitoring/...`, Coordination (#77) with `coordination`,
`coordination-db` (database `coordination`) and `coordination-migrator`, routed as `/api/coordination/...`,
Notifications (#80) with `notifications`, `notifications-db` (database `notifications`) and `notifications-migrator`,
routed as `/api/notifications/...`, Audit (#84) with `audit`, `audit-db` (database `audit`) and `audit-migrator`,
routed as `/api/audit/...`, and Insights (#86) with `insights`, `insights-db` (database `insights`) and
`insights-migrator`, routed as `/api/insights/...`; insights has a subscription `insights` on every topic. The context APIs validate Keycloak tokens
locally and Entra External ID tokens in Azure (#203): each container app gets the tenant's authority, the issuer
`https://<tenant ID>.ciamlogin.com/<tenant ID>/v2.0`, its own API app registration's client ID as the audience
(parameter `<context>-api-client-id`) and the BFF's client ID as the only authorized party, as
`CareBridge__Security__*` settings ([what the context APIs validate](../architecture/identity.md#what-the-context-apis-validate)).

### Demo reset

The synthetic data generator (`tools/SyntheticData`, #99) is published as the Container Apps **job** `demo-reset`. It
has a manual trigger only (no schedule, no event), one replica, no retry and a 30-minute timeout. A deployment never
starts it: `run-migration-jobs.sh` runs the `*-migrator` jobs only. An operator starts it:

```bash
az containerapp job start --name demo-reset --resource-group cb-dev-rg
az containerapp job execution list --name demo-reset --resource-group cb-dev-rg --output table
```

It empties the demo data of every context database and populates the synthetic dataset through the care-management,
monitoring and coordination APIs ([Demo data](../developer/demo-data.md#reset-the-demo)). Its managed identity
(`demo-reset-identity`) gets:

- a PostgreSQL role (`demo-reset-roles-postgres/`), with which it connects to the six context databases and the BFF's;
- Key Vault Secrets User (`demo-reset-roles-keyvault/`), with which it reads the client secret of its app registration
  in the external tenant, `synthetic-data-client-secret`.

The client ID of that registration is the parameter `synthetic-data-client-id`. The three APIs trust it as their machine
client (`CareBridge__Security__MachineClients__0`). Its token for each API asks for
`api://<tenant ID>/carebridge-<context>/.default`. The app registration and its secret are created by hand
([infra/entra](../../infra/entra/README.md#synthetic-data-generator)).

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
            pg[("PostgreSQL Flexible Server cb-&lt;env&gt;-psql-xxxxxx<br/>B2s, PostgreSQL 18, Entra auth only")]
            sb["Service Bus cb-&lt;env&gt;-sbns-xxxxxx<br/>Standard, local auth disabled"]
            kv["Key Vault cb-&lt;env&gt;-kv-xxxxxx<br/>Standard, RBAC"]
            law["Log Analytics cb-&lt;env&gt;-log"]
            appi["Application Insights cb-&lt;env&gt;-appi"]
            budget["Budget cb-&lt;env&gt;-budget"]
            ag["Action group cb-&lt;env&gt;-ag-ops"]
            slo["Availability test, SLO burn-rate alerts<br/>and the two dead-letter alerts"]
            wb["Workbook: CareBridge operations"]
            logic["Logic Apps cb-&lt;env&gt;-logic-pg-stop / -start<br/>(disabled unless postgres-auto-stop)"]
        end
    end
    idpull --> acr
    apps --> idapp
    idapp -->|Entra token| pg
    idapp -->|Data Sender + Data Receiver| sb
    idapp -->|Secrets User, Crypto Service Encryption User| kv
    ops["Operators group"] -->|Entra administrator| pg
    cae -->|logs| law
    appi -->|workspace-based| law
    apps -->|Azure Monitor exporter| appi
    slo -->|KQL on| law
    slo -->|DeadletteredMessages of| sb
    slo --> ag
    wb -->|KQL on| law
    budget --> ag
    logic -->|stop / start, Contributor on the server| pg
```

| Aspire resource | Azure resource | Configuration | Bicep module |
|---|---|---|---|
| `aca` | Container Apps managed environment, its user-assigned identity, Container Registry (`aca-acr`) | Consumption workload profile only, logs to `logs`, Aspire dashboard component on, registry Basic with the identity as `AcrPull` (no admin user) | `aca/`, `aca-acr/` |
| `postgres` | Azure Database for PostgreSQL Flexible Server | Burstable `Standard_B2s` (429 connections, 414 for users; B1ms's 35 do not hold the services' pools, see [connection budget](#cost-guardrails-97)), PostgreSQL 18, 32 GiB, 7-day backups, no HA, no geo-redundancy, **Microsoft Entra authentication only** (password authentication disabled), the operators' group as Entra administrator (#60), firewall rule "Allow Azure services" | `postgres/` |
| `<context>-db` | Database on that server | One per context, added by `AddCareBridgeContext` | `postgres/` |
| `messaging` | Service Bus namespace | Standard (topics and subscriptions), local (SAS) authentication disabled. Topics and subscriptions come from `AddCareBridgeIntegrationEvent`, the same declaration that configures the emulator | `messaging/` |
| `keyvault` | Key Vault | Standard, RBAC authorization, 7-day soft delete, purge protection off. Holds `bff-oidc-client-secret` and the persona passwords (written by `infra/entra`), `synthetic-data-client-secret` (written by hand, #99) and the key below | `keyvault/` |
| `bff-dataprotection-key` | Key Vault key `bff-dataprotection` | RSA 3072, wrap/unwrap only, not exportable; created once, ARM never replaces it | `bff-dataprotection-key/` (hand-written `src/AppHost/CareBridge.AppHost/azure/bff-dataprotection-key.bicep`) |
| `logs` | Log Analytics workspace | PerGB2018, 30-day retention, daily cap 0.5 GB | `logs/` |
| `appinsights` | Application Insights | Workspace-based on `logs` | `appinsights/` |
| `budget` | Consumption budget on the resource group | Monthly, alerts at 50, 80 and 100 % of actual and 100 % of forecast spend, to the action group `cb-<env>-ag-ops` (whose e-mail receiver is `alert-email`) and the resource group's Owners (#97) | `budget/` (hand-written `src/AppHost/CareBridge.AppHost/azure/budget.bicep`) |
| `postgres-schedule` | Logic Apps (Consumption) `cb-<env>-logic-pg-stop` and `cb-<env>-logic-pg-start` with system-assigned identities, Contributor on the PostgreSQL server only (#97) | Stop the server when demo hours end, start it at hh:45 before they begin (Monday to Friday by default); deployed **disabled** unless `postgres-auto-stop` is `true` ([cost guardrails](#cost-guardrails-97)) | `postgres-schedule/` (hand-written `azure/postgres-schedule.bicep`) |
| `alert-routing` | Action group `cb-<env>-ag-ops` (#96) | Global; an e-mail receiver only when `alert-email` holds an address | `alert-routing/` (hand-written `src/AppHost/CareBridge.AppHost/azure/alert-routing.bicep`) |
| `slo-alerts` | Standard availability test `cb-<env>-webtest-bff`, six scheduled query rules `cb-<env>-slo-<slo>-<window>-burn` (#96) the metric alert `cb-<env>-servicebus-dead-letters` and the scheduled query rule `cb-<env>-wolverine-dead-letters` (#278) | The BFF's `/health/ready` every 10 minutes from three locations; multi-window burn-rate alerts for the availability and latency SLOs ([quality attributes](../architecture/05-quality-attributes.md#service-level-objectives)); severity 3 while any topic of the Service Bus namespace has a dead-lettered message, or a running context reports rows in its `wolverine_dead_letters` table ([dead-letter alerts](../architecture/05-quality-attributes.md#dead-letter-alerts)) | `slo-alerts/` (hand-written `azure/slo-alerts.bicep`) |
| `workbook` | Workbook **CareBridge operations (cb-&lt;env&gt;)** (#96) | RED per service, the SLOs, the domain metrics and messaging health, on the Log Analytics workspace ([observability](../architecture/observability.md#azure-monitor-in-the-deployed-demo-96)) | `workbook/` (hand-written `azure/workbook.bicep`) |
| each v2 project | Container app in multiple-revision mode, or for a migrator a manually triggered Container Apps job (#59), and a user-assigned identity | Generated by Aspire per project, with least-privilege role assignments for what the project references | `<name>/`, `<name>-identity/`, `<name>-roles-*/` |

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
| Action group | `cb-<env>-ag-ops` (short name: the first 12 characters of `cb-<env>`) | `cb-dev-ag-ops` | 260 |
| Availability test, alert rules | `cb-<env>-webtest-bff`, `cb-<env>-slo-<availability\|latency>-<fast\|medium\|slow>-burn`, `cb-<env>-<servicebus\|wolverine>-dead-letters` | `cb-dev-slo-latency-fast-burn` | 260 |
| Logic Apps (PostgreSQL schedule) | `cb-<env>-logic-pg-<stop\|start>` | `cb-dev-logic-pg-stop` | 80 |
| Communication Services, Email Communication Service | `cb-<env>-acs-<suffix>`, `cb-<env>-ecs-<suffix>` (`notifications-email`, #80) | `cb-dev-acs-4f7k2m` | 63, global |
| Container app | the Aspire resource name | `bff`, `care-management`, `monitoring`, `coordination`, `notifications`, `audit`, `insights` | 32 |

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

No deployment parameter is a secret (#60): PostgreSQL and Service Bus use Microsoft Entra ID only, so there is no
administrator password or access key, and the BFF's OIDC client secret is a Key Vault reference that `infra/entra`
fills, not a parameter. No module has a `@secure()` parameter; `AppHostAzurePublishTests` checks that, and that no
`Password=`, `SharedAccessKey` or `AccountKey` appears in the Bicep.

| Setting | Where it is set | Default | Notes |
|---|---|---|---|
| `Azure__SubscriptionId` | Environment (`AZURE_SUBSCRIPTION_ID` for `deploy.sh`) | none, required | Aspire's deployment setting |
| `Azure__Location` | Environment (`AZURE_LOCATION`) | `eastus` | Set by the AppHost when not configured; also the `location` parameter of `main.bicep` |
| `Azure__ResourceGroup` | Environment (`AZURE_RESOURCE_GROUP`) | `cb-<env>-rg` | Set by the AppHost when not configured; `resourceGroupName` parameter of `main.bicep` |
| `budget-monthly-usd` | Aspire parameter, `Parameters__budget-monthly-usd` (`CAREBRIDGE_BUDGET_MONTHLY_USD`) | `100` | Whole US dollars; the default is published into `main.bicep`. It was `50` until the PostgreSQL server moved to B2s (#272, ADR-017) |
| `alert-email` | Aspire parameter, `Parameters__alert-email` (`CAREBRIDGE_ALERT_EMAIL`, a repository or environment variable in `deploy.yml` and `spin-up.yml`) | `none`, optional | The e-mail receiver of the action group that the SLO alerts (#96), the dead-letter alerts (#278) and the budget (#97) notify. `none` (published into `main.bicep`) or any value without `@` means no receiver: those alerts then show in the portal only, and the budget still e-mails the resource group's Owners. Personal, so it is never committed. It replaces `budget-alert-email` (`CAREBRIDGE_BUDGET_ALERT_EMAIL`), which `deploy.sh` now rejects |
| `postgres-auto-stop` | Aspire parameter, `Parameters__postgres-auto-stop` (`CAREBRIDGE_POSTGRES_AUTO_STOP`) | `false` | `true` enables the PostgreSQL stop schedule (#97); see [cost guardrails](#cost-guardrails-97) for what it costs in availability |
| `bff-oidc-authority` | Aspire parameter, `Parameters__bff-oidc-authority` (`CAREBRIDGE_BFF_OIDC_AUTHORITY`) | none, required | `https://<name>.ciamlogin.com/<tenant ID>/v2.0`, printed by `infra/entra`; `Bff__Authority` in the container app |
| `bff-oidc-client-id` | Aspire parameter, `Parameters__bff-oidc-client-id` (`CAREBRIDGE_BFF_OIDC_CLIENT_ID`) | none, required | The BFF app registration's client ID (a GUID), printed by `infra/entra`; `Bff__ClientId` |
| `entra-tenant-id` | Aspire parameter, `Parameters__entra-tenant-id` (`CAREBRIDGE_ENTRA_TENANT_ID`) | none, required | The external tenant; `Bff__ApiScopeTemplate` = `api://<tenant ID>/{audience}/access_as_user`, and the issuer every context API accepts, `CareBridge__Security__Issuer` = `https://<tenant ID>.ciamlogin.com/<tenant ID>/v2.0`. `bff-oidc-authority` and `bff-oidc-client-id` are also the context APIs' `CareBridge__Security__Authority` and `__AuthorizedParty` |
| `care-management-api-client-id` | Aspire parameter, `Parameters__care-management-api-client-id` (`CAREBRIDGE_CARE_MANAGEMENT_API_CLIENT_ID`) | none, required | The care-management API app registration's client ID (a GUID), printed by `infra/entra`; `CareBridge__Security__Audience` of the `care-management` container app (#203). Every context API added to the AppHost gets one, `<context>-api-client-id` (`CAREBRIDGE_<CONTEXT>_API_CLIENT_ID`), which `deploy.sh` and `deploy.yml` then list as well |
| `monitoring-api-client-id` | Aspire parameter, `Parameters__monitoring-api-client-id` (`CAREBRIDGE_MONITORING_API_CLIENT_ID`) | none, required | The monitoring API app registration's client ID, printed by `infra/entra`; `CareBridge__Security__Audience` of the `monitoring` container app (#69) |
| `coordination-api-client-id` | Aspire parameter, `Parameters__coordination-api-client-id` (`CAREBRIDGE_COORDINATION_API_CLIENT_ID`) | none, required | The coordination API app registration's client ID, printed by `infra/entra`; `CareBridge__Security__Audience` of the `coordination` container app (#77) |
| `notifications-api-client-id` | Aspire parameter, `Parameters__notifications-api-client-id` (`CAREBRIDGE_NOTIFICATIONS_API_CLIENT_ID`) | none, required | The notifications API app registration's client ID, printed by `infra/entra`; `CareBridge__Security__Audience` of the `notifications` container app (#80) |
| `audit-api-client-id` | Aspire parameter, `Parameters__audit-api-client-id` (`CAREBRIDGE_AUDIT_API_CLIENT_ID`) | none, required | The audit API app registration's client ID, printed by `infra/entra`; `CareBridge__Security__Audience` of the `audit` container app (#84) |
| `insights-api-client-id` | Aspire parameter, `Parameters__insights-api-client-id` (`CAREBRIDGE_INSIGHTS_API_CLIENT_ID`) | none, required | The insights API app registration's client ID, printed by `infra/entra`; `CareBridge__Security__Audience` of the `insights` container app (#86) |
| `postgres-admin-group-object-id`, `postgres-admin-group-name` | Aspire parameters (`CAREBRIDGE_POSTGRES_ADMIN_GROUP_OBJECT_ID`, `CAREBRIDGE_POSTGRES_ADMIN_GROUP_NAME`) | none, required | A Microsoft Entra group in the subscription's tenant that becomes a PostgreSQL Entra administrator; its members sign in as the group's name with their own token |
| Key Vault secret `bff-oidc-client-secret` | Written by `infra/entra/setup-entra.ps1` | none, required before the full deployment | Container app secret `bff--clientsecret` with `keyVaultUrl` and the BFF's identity; the value never passes through Aspire or Bicep |
| `synthetic-data-client-id` | Aspire parameter, `Parameters__synthetic-data-client-id` (`CAREBRIDGE_SYNTHETIC_DATA_CLIENT_ID`) | none, required | The synthetic data generator's app registration client ID (#99, created by hand, `infra/entra`); `CareBridge__ClientCredentials__ClientId` of the `demo-reset` job and `CareBridge__Security__MachineClients__0` of the care-management, monitoring and coordination container apps |
| Key Vault secret `synthetic-data-client-secret` | Written by hand ([infra/entra](../../infra/entra/README.md#synthetic-data-generator)) | none, required before the full deployment | Job secret `carebridge--clientcredentials--clientsecret` of `demo-reset`, with `keyVaultUrl` and the job's identity |
| `AzureLandingZone:Owner`, `:CostCenter` | `src/AppHost/CareBridge.AppHost/appsettings.json` | see above | Baked into the generated tags |
| `AzureLandingZone:LogDailyCapGb` | same | `0.5` | Log Analytics daily ingestion cap |
| `AzureLandingZone:DemoHoursStartUtc`, `:DemoHoursEndUtc`, `:DemoWeekdaysOnly` | same | `8`, `20`, `true` | The demo hours in which the SLOs count events (#96), and the PostgreSQL schedule's hours (#97) |
| `AzureLandingZone:WarmContextsDuringDemoHours` | same | `false` | `true` adds a KEDA `cron` rule that keeps one replica of every context API running during demo hours (#97) |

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
  alert-routing/ slo-alerts/ workbook/
                          hand-written (#96): the action group, the availability test, the SLO burn-rate alerts and
                          the two dead-letter alerts (#278), and the operations workbook
  postgres-schedule/      hand-written (#97): the Logic Apps that stop and start PostgreSQL around demo hours
  bff-dataprotection-key/ the Key Vault key that wraps the BFF's Data Protection keys (#60)
  bff/ bff-identity/ bff-roles-postgres/ bff-roles-keyvault/          the BFF (#49, #60)
  bff-migrator/ bff-migrator-identity/ bff-migrator-roles-postgres/   its migrator, a Container Apps job (#59)
  care-management/ care-management-identity/ care-management-roles-postgres/ care-management-roles-messaging/
  care-management-migrator/ care-management-migrator-identity/ care-management-migrator-roles-postgres/
                          the Care Management context (#63): its API and its migrator, a Container Apps job
  monitoring/ monitoring-identity/ monitoring-roles-postgres/ monitoring-roles-messaging/
  monitoring-migrator/ monitoring-migrator-identity/ monitoring-migrator-roles-postgres/
                          the Monitoring context (#69): its API and its migrator, a Container Apps job
  coordination/ coordination-identity/ coordination-roles-postgres/ coordination-roles-messaging/
  coordination-migrator/ coordination-migrator-identity/ coordination-migrator-roles-postgres/
                          the Coordination context (#77): its API and its migrator, a Container Apps job
  notifications/ notifications-identity/ notifications-roles-postgres/ notifications-roles-messaging/
  notifications-migrator/ notifications-migrator-identity/ notifications-migrator-roles-postgres/
                          the Notifications context (#80): its API and its migrator, a Container Apps job
  insights/ insights-identity/ insights-roles-postgres/ insights-roles-messaging/
  insights-migrator/ insights-migrator-identity/ insights-migrator-roles-postgres/
                          the Insights context (#86): its API and its migrator, a Container Apps job
  notifications-email/    hand-written (#80): Communication Services Email with an Azure-managed domain, and the
                          notifications API identity's role on it
  audit/ audit-identity/ audit-roles-postgres/ audit-roles-messaging/
  audit-migrator/ audit-migrator-identity/ audit-migrator-roles-postgres/
                          the Audit context (#84): its API and its migrator, a Container Apps job. audit-roles-postgres
                          makes the API's identity a PostgreSQL Entra administrator like every context API's, so in Azure
                          the log is tamper-evident (the hash chain) but not append-only at the database level; see
                          docs/architecture/audit-log.md, section 2, for the non-administrator principal that would make it so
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
container app module (used only when an app references another app's endpoint) and `location` in every role module
(`<app>-roles-postgres`, `-roles-keyvault`, `-roles-messaging`, which create role assignments or a database role, not a
regional resource). Publishing needs no Azure
login, so the job runs without credentials and on pull requests from forks.

Aspire 17 also has a built-in `aspire do publish-and-diff` step (`WithOutputDiffing`). It is experimental
(`ASPIREPIPELINES005`) and compares the output folder before and after regenerating it in place; the script keeps the
checkout untouched, prints a reviewable diff and adds the Bicep lint, so CareBridge uses the script.

## Deploy

The steps for applying the templates to your own subscription. This project does not run them (see
[A reference, not a deployment](#a-reference-not-a-deployment)).

### First deployment of an environment

The BFF's client secret, and the demo reset's (`synthetic-data-client-secret`, #99), have to be in the environment's Key
Vault before the full deployment, and the vault belongs to the environment, so a new environment is deployed in three
steps (details in [Identity and Access](../architecture/identity.md#first-deployment-of-an-environment)
and [`infra/entra`](../../infra/entra/README.md)):

```bash
az login                                                  # or azure/login with OIDC in CI (#59)
export AZURE_SUBSCRIPTION_ID=<subscription-id>
scripts/azure/deploy.sh dev --key-vault-only              # 1. resource group and Key Vault (aspire do provision-keyvault)
pwsh infra/entra/setup-entra.ps1 -TenantId <external tenant> -Environment dev \
  -SubscriptionId "$AZURE_SUBSCRIPTION_ID" -KeyVaultName <cb-dev-kv-...>   # 2. Entra apps, personas, secrets into the vault
az keyvault secret set --vault-name <cb-dev-kv-...> --name synthetic-data-client-secret \
  --file <file with the secret> --encoding utf-8                              # 2b. the demo reset's (infra/entra/README.md)
```

### Every deployment

```bash
export AZURE_SUBSCRIPTION_ID=<subscription-id>
export CAREBRIDGE_ALERT_EMAIL=<address>       # optional: SLO, dead-letter and budget alerts (#96, #278, #97)
export CAREBRIDGE_POSTGRES_AUTO_STOP=false    # optional: true stops PostgreSQL outside demo hours (#97)
export CAREBRIDGE_BFF_OIDC_AUTHORITY=<printed by setup-entra.ps1>
export CAREBRIDGE_BFF_OIDC_CLIENT_ID=<printed by setup-entra.ps1>
export CAREBRIDGE_ENTRA_TENANT_ID=<printed by setup-entra.ps1>
export CAREBRIDGE_CARE_MANAGEMENT_API_CLIENT_ID=<printed by setup-entra.ps1>   # and the other five <CONTEXT>_API_CLIENT_ID
export CAREBRIDGE_SYNTHETIC_DATA_CLIENT_ID=<the generator's app registration>    # #99
export CAREBRIDGE_POSTGRES_ADMIN_GROUP_OBJECT_ID=<operators group object ID>
export CAREBRIDGE_POSTGRES_ADMIN_GROUP_NAME=<operators group display name>
scripts/azure/deploy.sh dev                   # 3. wraps: aspire deploy --environment dev
scripts/azure/deploy.sh dev --dry-run         # checks the inputs and prints the command only
```

None of these values is a secret, so in GitHub Actions they are plain variables of the `dev` and `demo` environments:
the [deploy workflow](ci-cd.md#deploy-workflow) (#59) runs the same script with the same values, after signing in with
OpenID Connect. It also runs `deploy.sh <env> --migration-jobs` first, which deploys only the migration jobs
(`aspire do deploy-<migrator>`), so that the jobs can run before the apps change.
After the first full deployment, run `setup-entra.ps1` once more with `-BffUrl https://<the BFF's FQDN>` to register
its redirect URIs. `deploy.sh` refuses to run if the old `Parameters__bff-oidc-client-secret` is still set.

The signed-in identity needs **Owner** (or Contributor plus User Access Administrator) on the subscription:
`aspire deploy` creates the resource group, the resources and the role assignments of the managed identities. Docker
must be running once the AppHost has projects, because `aspire deploy` builds and pushes their images to the registry.
`aspire deploy --environment demo` (or `deploy.sh demo`) creates the second environment from the same AppHost with
`demo` names and tags; its Bicep is generated at deploy time and not committed.

## Cost guardrails (#97)

ADR-017's guardrails as they are built into the templates. The estimate they lead to is in
[ADR-017](../decisions/017-azure-container-apps-hosting.md#revised-estimate-with-scale-to-zero-97).

**Scale to zero.** Which app may go to zero replicas, decided per app (`ConfigureScaleToZero` in
`AzureLandingZoneExtensions.cs`):

| App | `minReplicas` | Scale rules | Why |
|---|---|---|---|
| `bff` | **1** (and `maxReplicas: 1`) | none | Cannot go to zero: it is the public entry point, and the availability test (#96) calls it from three locations every 10 minutes, so it would be woken every few minutes anyway; its SignalR hub keeps connections, and the Service Bus listener that feeds them must run to push live updates; one replica because the hub has no backplane. A replica at its minimum count that does nothing is billed at the idle rate |
| `care-management`, `monitoring`, `coordination`, `notifications`, `audit`, `insights` | **0** (and `maxReplicas: 2`, the [connection budget](#cost-guardrails-97)) | `http` (one replica per 10 concurrent requests); with `AzureLandingZone:WarmContextsDuringDemoHours`, also `demo-hours`, a KEDA `cron` rule that keeps one replica from the start to the end of demo hours | They run only while the BFF calls them. Their integration events wait, durably, in their Service Bus subscriptions and are consumed when the context next starts; their timers catch up then too: the milestone scheduler runs when the host starts, and alert escalations, missed appointments and e-mail retries are scheduled messages in their databases that fire once a replica runs. A cold start counts against the latency SLO |
| Migration jobs | none (jobs) | manual trigger | Run once per deployment and stop |

Service Bus scale rules (KEDA `azure-servicebus`), which ADR-017 planned for the message consumers, are not used: the
scaler reads subscription lengths with Manage rights, that is the Azure Service Bus Data Owner role, and the apps'
identities have Data Sender and Data Receiver only (#60). Giving a scaler identity Data Owner would hand those rights
to the app that carries it. The `cron` rule is the alternative: predictable and without new rights. It is off by
default because a replica held above `minReplicas: 0` is billed at the active rate, about $42 a month for the six
contexts over weekday demo hours.

**PostgreSQL connection budget (#272).** Every Npgsql pool that connects to the server has a `Maximum Pool Size`,
which the AppHost appends to each app's connection string (`CareBridgePostgresConnectionBudget` in CareBridge.Hosting,
applied last by `ApplyPostgresPoolCaps`), so the generated Bicep carries it, for example
`'${postgres_outputs_connectionstring};Database=monitoring;Maximum Pool Size=7'`. The same caps apply in run mode, so
the performance tests (#91) load the services with the pools they have here. The most connections all of them can
open together, with the previous revision of every app still running during a deployment:

| Who | Count | Pools | `Maximum Pool Size` | Connections |
|---|---|---|---|---|
| Context APIs | 6 apps × 2 revisions × 2 replicas (`maxReplicas`) | 2 (EF Core, Wolverine) | 7 | 336 |
| BFF | 1 app × 2 revisions × 1 replica | 1 (EF Core) | 20 | 40 |
| Migration job | one at a time (`run-migration-jobs.sh`), one replica | 2 (EF Core, Wolverine's tables) | 5 | 10 |
| Demo reset job (#99) | one replica, counted in full: an operator may start it during a deployment | 1 per database, 7 databases (the six contexts' and the BFF's) | 1 | 7 |
| Operators (psql, pg_dump) | reserved | | | 10 |
| **Total** | | | | **403** of B2s's **414** user connections |

`AppHostPostgresConnectionBudgetTests` computes the same sum from the publish model and the committed SKU and fails when
it exceeds the SKU's user connections. A server first created with another SKU keeps that SKU's default
`max_connections` after a resize ([limits](https://learn.microsoft.com/azure/postgresql/configure-maintain/concepts-limits#maximum-connections)):
set it to 429 and restart the server once (`az postgres flexible-server parameter set --name max_connections --value 429`,
then `az postgres flexible-server restart`). The built-in PgBouncer is not an alternative: Burstable servers do not
have it, and Wolverine's session-level advisory locks would not survive its transaction pooling. The decision and the
cost are in [ADR-017](../decisions/017-azure-container-apps-hosting.md#connection-budget-272).

**PostgreSQL stop schedule.** `postgres-schedule/` holds two Logic Apps (Consumption) that call the server's `stop` and
`start` operations through Azure Resource Manager with their own managed identities: stop when demo hours end, start
at hh:45 of the hour before they begin. It runs in Azure, not as a scheduled GitHub workflow (no cron workflows,
nothing that needs credentials outside Azure), and it is **off by default** (`postgres-auto-stop`, deployed disabled):
with the server stopped, the demo answers errors outside demo hours, and a deployment then fails at the migration jobs.
`deploy.yml` and `spin-up.sh` therefore start a stopped server first (`scripts/azure/postgres-power.sh <rg> start`).
Turned on, it saves about $8 a month. Azure restarts a server that has been stopped for seven days; the weekday
schedule never leaves it stopped that long.

**Budget.** The budget's 50, 80 and 100 % (and forecast 100 %) notifications go to the action group, so to
`CAREBRIDGE_ALERT_EMAIL`, the same address as the SLO alerts, and to the resource group's Owners.

## Spin up

```bash
scripts/azure/spin-up.sh dev                  # PostgreSQL, Key Vault, secret check, migrations, deploy, traffic, probes
scripts/azure/spin-up.sh dev --smoke          # ... and the Playwright @smoke tests
```

`spin-up.sh` (#97) brings an environment back after a teardown, or after the stop schedule, by reusing the deploy
scripts: it starts a stopped PostgreSQL server, provisions the Key Vault (`deploy.sh --key-vault-only`), checks that the
vault holds `bff-oidc-client-secret` and `synthetic-data-client-secret`, deploys and runs the migration jobs, deploys everything, sends the traffic to the
new revisions, waits until they are healthy and probes the BFF. After a teardown the vault is new and empty, so the
first run stops with exit status 3 and prints the `setup-entra.ps1` command that fills it; run it, then spin up again.
The `Spin up` workflow (`.github/workflows/spin-up.yml`, manual only) runs the script with the deploy workflow's
variables, after signing in with OpenID Connect in the environment's GitHub Environment.

## Tear down

```bash
scripts/azure/teardown.sh dev --dry-run               # lists what would be deleted
scripts/azure/teardown.sh dev                         # asks you to type the resource group name
scripts/azure/teardown.sh dev --confirm cb-dev-rg     # no prompt: the name must be the resource group it deletes
scripts/azure/teardown.sh dev --yes                   # no prompt, no check
```

The `Teardown` workflow (`.github/workflows/teardown.yml`, #97, manual only) takes the environment and a `confirm`
input that must be the resource group's name: its first job compares them before it signs in to Azure, and
`teardown.sh --confirm` compares them again before its first `az` call, so a mistyped name deletes nothing. The
teardown job runs in the environment's GitHub Environment (`demo` waits for a reviewer) with OpenID Connect.

The script (Azure CLI) deletes, in this order: the budget; the Log Analytics workspace with `--force`, so it is not
kept recoverable for 14 days and silently restored with its old data when the environment is recreated; the resource
group with everything in it; and then **purges** every soft-deleted Key Vault tagged `app=carebridge`, `env=<env>`, so
the vault and its secrets are really gone. PostgreSQL keeps a deleted server's backups for five days at no charge;
there is nothing to purge. The data is synthetic and reseeded, so nothing of value is lost (ADR-010, ADR-013).

## How it is verified locally

Every check below runs without Azure credentials, on a developer machine with Docker and in CI on every pull request:

| Check | Where | What it proves |
|---|---|---|
| Drift, `bicep build`, `bicep lint` | [`scripts/ci/verify-azure-infra.sh`](../../scripts/ci/verify-azure-infra.sh), CI job `azure-infra` ([drift check](#drift-check)) | `infra/azure` is exactly what `aspire publish --environment dev` generates from the AppHost, compiles, and lints clean apart from the documented Aspire warnings |
| Trivy's Azure checks | the same script, with the Trivy pinned in [`install-trivy`](../../.github/actions/install-trivy/action.yml) | Every module, compiled to an ARM template, passes Trivy's `azure-arm` misconfiguration checks apart from the two reviewed Key Vault exceptions in [`.trivyignore.yaml`](../../.trivyignore.yaml) (no network ACL and no purge protection, both explained under [Security notes](#security-notes)). Trivy's Azure checks cover few of the resource types used here (Key Vault, today); a trial of checkov found no more coverage and only findings that restate these design choices, so it is not used |
| AppHost publish tests | `AppHostAzurePublishTests`, `AppHostAzureMonitorTests`, `AppHostCareManagementModelTests`, `AppHostMonitoringModelTests`, `AppHostCoordinationModelTests`, `AppHostNotificationsModelTests`, `AppHostAuditModelTests`, `AppHostInsightsModelTests`, `AppHostRunModeModelTests` in `tests/CareBridge.AppHost.Tests`, CI job `unit-tests` | No `@secure()` parameter, password, SAS or account key in the Bicep; PostgreSQL with Entra authentication only; Service Bus without local authentication; the BFF's client secret as a Key Vault reference read with its own identity; every migrator a manually triggered Container Apps job that runs once without retries; the BFF in multiple-revision mode; the care-management, monitoring and coordination APIs with the complete Entra External ID trust configuration (authority, issuer, its client ID as audience, the BFF as authorized party, no HTTP metadata, #203); `aspire run` never touching Azure; every container app exporting to Application Insights, no e-mail address in the Bicep, the SLO targets and burn-rate windows, and a workbook that charts exactly the `carebridge.*` instruments the code defines (#96); the context APIs at `minReplicas: 0` with an HTTP rule and the optional cron rule, the BFF at one replica, the PostgreSQL schedule disabled by default, and the budget on the action group (#97, `AppHostCostGuardrailsTests`); every PostgreSQL connection string with a `Maximum Pool Size`, the same in run mode, and all pools together within the server SKU's user connections (#272, `AppHostPostgresConnectionBudgetTests`) |
| Entra-shaped tokens | `EntraExternalIdTokenTests` in `tests/BuildingBlocks.Security.Tests`, CI job `unit-tests` | A service configured as a context API is in Azure accepts v2 access tokens of Entra's shape, signed by a test key, with the permissions of their `roles`, and rejects a wrong `aud`, `azp` or `iss` (401) and a token without a known role (403) |
| Deployment scripts against a fake `az` | [`scripts/azure/tests/cd-scripts.test.sh`](../../scripts/azure/tests/cd-scripts.test.sh) with [`fake-az`](../../scripts/azure/tests/fake-az), after ShellCheck, CI job `azure-infra` ([testing the deployment scripts](ci-cd.md#testing-the-deployment-scripts)) | The exact `az` and `aspire` calls of `deploy.sh`, `run-migration-jobs.sh`, `revisions.sh` (capture, switch, health wait, rollback, retire), `post-deploy-smoke.sh` and `teardown.sh`: its `--dry-run` deletes nothing, it refuses to delete without `--yes` or a matching `--confirm` when there is no terminal to confirm on, a `--confirm` with any other name than the resource group stops it before its first `az` call, and it deletes the budget, the workspace (with `--force`) and the resource group, then purges the vault, in that order and always in the named subscription. `postgres-power.sh` starts only stopped servers and stops only ready ones; `spin-up.sh` runs its steps in order, stops with exit status 3 before any deployment when the vault lacks the BFF's client secret, and never prints a secret (#97) |
| Entra setup against a fake Microsoft Graph | [`scripts/ci/verify-entra-setup.ps1`](../../scripts/ci/verify-entra-setup.ps1), CI job `azure-infra` ([checking the script](../../infra/entra/README.md#checking-the-script)) | `setup-entra.ps1` passes PSScriptAnalyzer; `-PlanOnly` derives the APIs, roles and personas from the realm file and invalid input is rejected; against in-memory fakes of Graph and Key Vault, a first run creates everything without printing a secret, a second run changes nothing, a recreated vault gets a new client secret and new persona passwords, `-RotateClientSecret` keeps one previous secret, and `-WhatIf` writes nothing |
| Migrator container | `scripts/ci/container-images.sh smoke bff-migrator`, `images.yml` ([container images](container-images.md#non-root-and-read-only-root-filesystem)) | The `carebridge-bff-migrator` image, run as its Container Apps job runs it (only its connection string, read-only root filesystem, no capabilities), migrates an empty PostgreSQL 18 container and exits with `0`; a second run exits with `0` and changes neither the schema nor the migration history |
| End to end, against Aspire | CI job `e2e-smoke` ([end-to-end tests](ci-cd.md#end-to-end-tests)) | The same Playwright `@smoke` suite that `post-deploy-smoke.sh` runs after a deployment passes against the AppHost, with every persona signing in through Keycloak, which carries the same roles, audiences and personas as `infra/entra` (both read `infra/keycloak/carebridge-realm.json`) |

### Not verified against real Azure

Out of scope, because this project does not deploy: these need a subscription and an external tenant, and are left to
whoever applies the templates.

- `aspire deploy` and `aspire do deploy-<migrator>` creating an environment from scratch, and `teardown.sh` removing
  it; ARM validation (`what-if`): quotas, PostgreSQL 18 and B2s availability in the region, name collisions.
- The real `az` responses and the deploying identity's permissions; the deploy workflow on GitHub (OIDC token exchange,
  environment approval) and how ARM treats traffic of a multiple-revision app on a redeployment
  ([deploy workflow](ci-cd.md#what-is-verified-locally-and-what-is-out-of-scope)).
- Managed identities signing in to PostgreSQL (the user name taken from the token) and Wolverine with Service Bus Data
  Sender and Receiver only; the Key Vault reference resolving on the first deployment; `aspire do provision-keyvault`
  in non-interactive mode.
- Microsoft Graph accepting `setup-entra.ps1`'s request bodies (the user flow in particular) and its Graph permissions;
  the claims Entra issues; the personas signing in through Entra External ID's pages; a context API accepting a token
  Entra issued (#203 tests the documented token shape and issuer, signed with a test key).
- The budget's `startDate` on redeploys in a later month, and the Aspire dashboard component's cost and access in ACA.
- The `demo-reset` job (#99): its client credentials token from Entra External ID for the three APIs (an app
  registration with application permissions, created by hand), and its reset. The reset runs `TRUNCATE` on tables the
  migrators' identities created. Locally the PostgreSQL owner runs it. In Azure the job's identity is an Entra
  administrator like theirs, but whether it may truncate tables it does not own is not verified: it may need grants that
  no migrator writes yet.
- The workbook's and the alert rules' KQL against real Application Insights data (column names and the exporter's
  mapping of tags into `Properties` are taken from the documentation; the instrument names are checked against the
  code), the availability test reaching the BFF, and an alert e-mail arriving (#96); the dead-letter alerts firing on a
  real namespace's `DeadletteredMessages` and on real `AppMetrics` rows of the dead-letter gauge (#278).
- The Logic Apps' runs (the recurrence in UTC, the managed identity calling `stop` and `start`), the KEDA `cron` rule,
  the context APIs' cold starts, idle billing of the BFF's replica, the budget notifying the action group, and the
  `Spin up` and `Teardown` workflows on GitHub (#97).

## Security notes

- **No passwords.** PostgreSQL has password authentication disabled and Service Bus has SAS keys disabled; apps use
  their managed identities (`AZURE_CLIENT_ID`, see [Identity and Access](../architecture/identity.md)). Aspire makes an
  app's identity a PostgreSQL Entra administrator when the app references the server; narrowing that to per-database
  roles is a follow-up of #60.
- **Operators** sign in to PostgreSQL as members of the administrator group (parameters
  `postgres-admin-group-object-id`, `postgres-admin-group-name`) with their own Entra token
  (`az account get-access-token --resource-type oss-rdbms`), never with a shared password.
- **Least privilege.** Context APIs get Azure Service Bus Data Sender and Data Receiver instead of Aspire's default Data
  Owner; the BFF gets only Key Vault Secrets User and Key Vault Crypto Service Encryption User (vault scope).
- **Network.** The PostgreSQL firewall rule "Allow Azure services" (`0.0.0.0`) is Aspire's default for public access;
  combined with Entra-only authentication it is acceptable for `dev` and `demo`. Private endpoints would add a fixed
  monthly cost per endpoint and the ACA management charge (ADR-017).
- **Key Vault** uses RBAC; no access policies. Its network ACL allows all networks, because the container apps reach it
  through its public endpoint (no virtual network in the Consumption environment, no private endpoint for the reason
  above). Purge protection is off so that teardown can free the name; turn it on for anything that is not throwaway.
  Both are the reviewed Trivy exceptions in `.trivyignore.yaml` ([How it is verified locally](#how-it-is-verified-locally)).

## Follow-up issues

| Issue | What it adds on top of this landing zone |
|---|---|
| [#58](https://github.com/artemsemdev/CareBridge/issues/58) | Done: container images (SDK container publishing, chiseled, non-root, SBOM, provenance), including the BFF image with the SPA build in `wwwroot`, pushed to GHCR. Pushing them to this landing zone's registry is part of #59 ([container images](container-images.md#azure-container-registry-59)) |
| [#59](https://github.com/artemsemdev/CareBridge/issues/59) | Done as a reference, verified locally and not deployed by this project: `deploy.yml` with GitHub OIDC (federated credential, no secret), migrators as Container Apps jobs run before `aspire deploy`, the non-secret `CAREBRIDGE_*` values as environment variables, health probes and Playwright `@smoke` with a persona sign-in, automatic rollback to the previous revisions ([deploy workflow](ci-cd.md#deploy-workflow)). Open: promoting the GHCR images instead of building them in the deploy job |
| [#60](https://github.com/artemsemdev/CareBridge/issues/60) | Done as a reference, verified locally and not deployed by this project: Entra connection to PostgreSQL and Service Bus in the building blocks, operator administrator group, least-privilege roles, Key Vault reference for the BFF's client secret, Key Vault-wrapped Data Protection keys, `infra/entra` ([Identity and Access](../architecture/identity.md)). Open: per-database PostgreSQL roles instead of Aspire's per-app administrators |
| [#96](https://github.com/artemsemdev/CareBridge/issues/96) | Done as a reference, verified locally and not deployed by this project: Azure Monitor export from every container app, the availability test, SLO burn-rate alerts, the action group and the operations workbook ([quality attributes](../architecture/05-quality-attributes.md#service-level-objectives)) |
| [#97](https://github.com/artemsemdev/CareBridge/issues/97) | Done as a reference, verified locally and not deployed by this project: the context APIs scale to zero, the PostgreSQL stop schedule (Logic Apps, off by default), the budget on the action group, `spin-up.sh`, `postgres-power.sh`, `teardown.sh --confirm`, and the manual `spin-up.yml` and `teardown.yml` ([cost guardrails](#cost-guardrails-97)) |
| [#116](https://github.com/artemsemdev/CareBridge/issues/116) | Done, on kind only: the same AppHost publishes a Helm chart to `deploy/kubernetes/chart`, checked for drift and smoke-tested on a kind cluster in CI; not deployed to AKS ([Kubernetes](kubernetes.md)) |
