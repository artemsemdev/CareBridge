# ADR-017: Host on Azure Container Apps via `aspire deploy`; Defer AKS

**Status:** Accepted
**Date:** 2026-12-02
**Deciders:** Solution architect
**Supersedes:** [ADR-002](002-azure-kubernetes-service.md), [ADR-007](007-workload-identity.md)
**Related:** [Rewrite plan](../v2/rewrite-plan.md), [ADR-013](013-strangler-fig-rewrite.md), [#29](https://github.com/artemsemdev/CareBridge/issues/29), [#57](https://github.com/artemsemdev/CareBridge/issues/57), [#59](https://github.com/artemsemdev/CareBridge/issues/59), [#97](https://github.com/artemsemdev/CareBridge/issues/97), [#272](https://github.com/artemsemdev/CareBridge/issues/272), [#116](https://github.com/artemsemdev/CareBridge/issues/116)

## Context

v0.6 documents an AKS platform (ADR-002) with Helm, NGINX ingress, KEDA, per-namespace isolation and Workload Identity (ADR-007). None of it was built. Its own cost table put the portfolio deployment at **$240–300/month**, about half of it for two always-on AKS nodes.

The v2 target is different:

- **One maintainer**, working part-time. Every hour spent on cluster upgrades, node pools, ingress controllers or certificates is an hour not spent on the product.
- **A public, always-on demo** with persona logins and synthetic data (ADR-010). Traffic is low and bursty: a reviewer clicks through for ten minutes, then nothing happens for hours.
- **Cost sensitivity.** The demo is paid for privately and must stay cheap even when nobody is looking at it (risk "Azure cost of an always-on demo" in the rewrite plan).
- **Aspire 17** is the deployment model (rewrite plan §3.2). `aspire deploy` reads the Aspire app model, generates Bicep and deploys to Azure Container Apps (ACA) without hand-written manifests. Aspire's documentation now recommends `aspire deploy` for new Azure deployments; the Azure Developer CLI (`azd`) remains supported but is no longer the default path.

AKS is disproportionate for this. Its node pools bill while idle, and it adds an operational surface (upgrades, ingress, KEDA, webhook-based identity) that demonstrates Kubernetes skills but not the product. ACA runs on Kubernetes and KEDA underneath, scales to zero, and is the target that Aspire's deployment pipeline supports first-class.

## Decision

Host CareBridge v2 on **Azure Container Apps**, provisioned and deployed with **`aspire deploy`** from the Aspire AppHost. AKS is deferred to stretch milestone M9.

**Platform (per environment, one resource group each):**

| Concern | Choice |
|---|---|
| Compute | One ACA environment (workload profiles, **Consumption profile only**). One container app per bounded context plus the BFF. `minReplicas: 0` wherever possible; HTTP apps scale on requests. *Amended in #97:* message consumers do **not** scale on subscription depth, because the KEDA `azure-servicebus` scaler needs Manage rights (Azure Service Bus Data Owner) that the apps' identities do not get (#60); the context APIs scale on HTTP requests, optionally with a KEDA `cron` rule that keeps them warm during demo hours, and the BFF keeps one replica ([cost guardrails](../deployment/azure.md#cost-guardrails-97)). |
| Jobs | Each context's migrator runs as an **ACA job** (manual trigger) before a new revision receives traffic (#59). The job runs the migrator image, not a bare EF Core bundle, because the migrator also creates the Wolverine tables (amended in #59). Periodic work that must run while everything is scaled to zero uses scheduled ACA jobs. |
| Images | Built with .NET SDK container publishing (no Dockerfiles) on the chiseled Ubuntu ASP.NET Core image, running as a non-root user and compatible with a read-only root filesystem; CI scans each image and publishes it to GitHub Container Registry with signed build provenance and SBOM attestations (#58, [container images](../deployment/container-images.md)). The container apps pull from **Azure Container Registry, Basic**, with managed identity and no admin user; #59 promotes the attested images there. |
| Data | **Azure Database for PostgreSQL Flexible Server**, Burstable **B2s**, PostgreSQL 18, 32 GiB storage, one server with a database per context. **Microsoft Entra authentication only**; no password-bearing connection strings (#60). *Amended in #272:* B2s instead of B1ms, whose 35 user connections cannot hold the services' connection pools; every pool has a `Maximum Pool Size` ([connection budget](#connection-budget-272)). |
| Messaging | **Azure Service Bus Standard** (topics and subscriptions; Wolverine transport per ADR-016). |
| Secrets | Azure Key Vault (Standard, RBAC mode) for the few secrets that cannot be replaced by identity, such as the OIDC client secret (ADR-018). Which identity reaches what, and how, is in [Identity and Access](../architecture/identity.md) (#60). |
| Observability | One Log Analytics workspace + workspace-based Application Insights; OpenTelemetry exporters from ServiceDefaults. |
| Identity | **User-assigned managed identities, one per container app and job** (Aspire's default since 9.2), each with least-privilege role assignments. Code uses `DefaultAzureCredential`, so nothing changes between local, CI and Azure. |

**Provisioning:** the Bicep that `aspire publish --environment dev` generates from the AppHost is **committed under `infra/azure/`** and reviewed like code; the CI job `azure-infra` regenerates it, fails on any difference, and runs `bicep build` and `bicep lint`, so the committed files cannot drift from the AppHost (#57). Customizations (budgets, tags, naming, Entra-only auth, log caps) live in the AppHost's `ConfigureInfrastructure` callbacks, an Azure.Provisioning naming resolver, or a hand-written Bicep module that the AppHost adds (the budget), never as portal changes. The topology, naming convention, parameters and the deploy and teardown scripts are described in [Azure landing zone](../deployment/azure.md).

**Environments:**

| Environment | Trigger | Purpose |
|---|---|---|
| `dev` | Automatic on every merge to `master` | Integration target for the pipeline; smoke tests gate it. May be torn down when idle. |
| `demo` | Manual, behind a GitHub Environment with required reviewer approval | The public portfolio URL. Promoted from an image already verified on `dev`. |

**CI/CD authentication:** GitHub Actions signs in to Azure with **OpenID Connect federated credentials** (one per GitHub Environment, subject `repo:artemsemdev/CareBridge:environment:<name>`). The repository stores only non-secret identifiers (tenant, subscription, client ID) as variables. There are **no stored cloud secrets**: the workflow uses `azure/login` with OIDC (workload identity federation), then runs `aspire deploy --environment <name>` with the `Azure__*` settings and AppHost `Parameters__*` values supplied as environment variables.

### Estimated monthly cost: `demo` environment

Assumptions: region **East US**, pay-as-you-go retail prices in USD from the Azure Retail Prices API (the data behind the official pricing pages), retrieved **2026-12-02**. Seven container apps (six contexts at 0.25 vCPU / 0.5 GiB, BFF at 0.5 vCPU / 1 GiB). "Low" means everything scales to zero and the demo is used about 1 hour/day. "High" means about 3 active hours/day plus the BFF kept warm (`minReplicas: 1`, billed at the idle rate) to avoid cold starts. **This is an estimate, not a quote.** Taxes, currency conversion and future price changes are excluded.

| Resource | Unit prices used | Low | High |
|---|---|---|---|
| Container Apps (Consumption) | vCPU $0.000024/s active, $0.000003/s idle; memory $0.000003/GiB-s; $0.40 per million requests. Free per subscription/month: 180,000 vCPU-s, 360,000 GiB-s, 2 M requests | $1 | $24 |
| PostgreSQL Flexible Server B1ms | $0.017/hour compute; $0.115/GB-month storage (32 GiB); backup storage free up to the provisioned size | $10 (stopped ~12 h/day) | $16 (always on) |
| Service Bus Standard | Base charge $10/month (per subscription); first 13 M operations included, then $0.80 per million | $10 | $11 |
| Container Registry Basic | $0.1666/day per registry | $5 | $5 |
| Log Analytics + Application Insights | Ingestion $2.30/GB after the first 5 GB/month per billing account; daily cap set | $0 | $7 (~8 GB/month) |
| Key Vault Standard | $0.03 per 10,000 operations | < $1 | < $1 |
| Managed identities, ACA environment, budgets | No charge, as long as the environment has no dedicated profile, private endpoint or planned-maintenance window (these add the ACA management meter, $0.10/hour) | $0 | $0 |
| Outbound data transfer | Low-volume demo; to be confirmed against bandwidth pricing | $0 | $1 |
| **Total** | | **≈ $26** | **≈ $65** |

**Estimated range: $25–65/month**, a tenth to a quarter of the v0.6 AKS estimate. Caveats: the ACA free grant, the Log Analytics free 5 GB and the Service Bus base charge are shared per subscription or billing account, so `dev` and `demo` in one subscription share the grants and pay the Service Bus base once. A running `dev` environment mainly adds its own PostgreSQL server and registry (about $15–21/month) unless it is torn down when idle. If the warm BFF does not qualify for idle billing (it must stay below 0.01 vCPU), the high case rises by about $25. Entra External ID costs are covered by ADR-018.

### Estimated monthly cost: `dev` environment

Added with the landing zone (#57). Same source and assumptions as above: region **East US** (`eastus`, the landing zone's default), pay-as-you-go retail prices in USD from the [Azure Retail Prices API](https://prices.azure.com/api/retail/prices), queried **2026-12-02** (meter names below). `dev` is the landing zone in `infra/azure` plus the walking skeleton: two or three small apps (0.25–0.5 vCPU) that scale to zero and are used about one hour per working day. "Typical" keeps PostgreSQL running around the clock, because the stop schedule arrives with #97. "Upper bound" is what the guardrails are meant to catch: the Log Analytics daily cap reached every day and one app kept warm. **This is an estimate, not a quote.** Taxes, currency conversion and future price changes are excluded.

| Resource | Retail meter and unit price | Typical | Upper bound |
|---|---|---|---|
| PostgreSQL Flexible Server B1ms | "B1MS" $0.017/hour × 730 h = $12.41; "Storage Data Stored" $0.115/GB-month × 32 GB = $3.68; backup storage free up to the provisioned size | $16.09 | $16.09 |
| Service Bus Standard | "Standard Base Unit" $10/month (hourly meter $0.013441/h); first 13 M operations included, then $0.80 per million | $10.00 | $11 |
| Container Apps (Consumption, scale to zero) | vCPU $0.000024/s active, $0.000003/s idle; memory $0.000003/GiB-s; $0.40 per million requests; free per subscription: 180,000 vCPU-s, 360,000 GiB-s, 2 M requests. Typical use (3 apps × 0.5 vCPU × 1 h × 22 days ≈ 119,000 vCPU-s) stays in the free grant; the upper bound keeps one 0.5 vCPU / 1 GiB app warm at the idle rate all month | $0 | $12 |
| Container Registry Basic | "Basic Registry Unit" $0.1666/day × 30.4 days; 10 GB storage included | $5.07 | $5.07 |
| Log Analytics + Application Insights | "Analytics Logs Data Ingestion": first 5 GB/month free per billing account, then $2.30/GB; retention up to 31 days included. Daily cap 0.5 GB, so at most 15.2 GB/month | $0 | $23.46 |
| Key Vault Standard | "Operations" $0.03 per 10,000 | < $0.01 | < $0.01 |
| Managed identities, ACA environment (Consumption only), budget | No charge | $0 | $0 |
| Aspire dashboard component in ACA | No meter in the Retail Prices API; to be confirmed on the first deployment | $0 | $0 |
| Outbound data transfer | Within the free 100 GB/month | $0 | $0 |
| **Total** | | **≈ $31** | **≈ $68** |

With the #97 stop schedule (PostgreSQL stopped 12 hours a day) the typical case drops to **≈ $25**, and a torn-down `dev` costs nothing. The `dev` budget defaulted to **$50/month** (`budget-monthly-usd`; **$100** since #272, see [connection budget](#connection-budget-272)), above the typical case and below the upper bound, so a runaway log volume or a forgotten warm replica triggers the 80 % or 100 % alert well before the month ends. If `dev` and `demo` share a subscription, the Service Bus base charge, the ACA free grant and the free 5 GB of Log Analytics are shared, so the second environment adds less than its table suggests (see the caveats of the `demo` estimate).

### Revised estimate with scale to zero (#97)

Added in #97, which built the scale-to-zero and stop-schedule guardrails, and after #96, which added the monitoring.
Same method: region **East US** (`eastus`), pay-as-you-go retail prices in USD from the
[Azure Retail Prices API](https://prices.azure.com/api/retail/prices), retrieved **2026-12-05**; same app sizes (six
contexts at 0.25 vCPU / 0.5 GiB, BFF at 0.5 vCPU / 1 GiB). What changed in the assumptions:

- **Scale to zero, as built:** the six context APIs have `minReplicas: 0` and run only while they receive requests,
  plus the platform's 5-minute cool-down. The BFF keeps **one replica around the clock** (it cannot go to zero, see
  [cost guardrails](../deployment/azure.md#cost-guardrails-97)), billed at the idle rate while it does nothing. Idle
  billing applies only to a replica at a `minReplicas` above zero; any replica above the minimum is billed active.
- **Low:** the demo is used about 1 hour on each weekday (21.7 a month), every context wakes for it, and the PostgreSQL
  stop schedule is on (`postgres-auto-stop=true`: running 07:45–20:00 on weekdays, 266 hours).
- **High:** about 3 active hours every day (30.4 a month), PostgreSQL always on (the default), Log Analytics at about
  8 GB a month.
- The ACA free grant (180,000 vCPU-s, 360,000 GiB-s, 2 M requests per subscription) is applied to the active seconds.

| Resource | Retail meter and unit price | Low | High |
|---|---|---|---|
| Container Apps, six context APIs (scale to zero) | "Standard vCPU Active Usage" $0.000024/s; "Standard Memory Active Usage" $0.000003/GiB-s; free grant first | in the free grant: 1 h 5 min × 21.7 days × 1.5 vCPU ≈ 127,000 vCPU-s | with the BFF's active hours, 670,000 vCPU-s less the grant |
| Container Apps, BFF (one replica, idle when unused) | "Standard vCPU Idle Usage" $0.000003/s; memory $0.000003/GiB-s at either rate | together with the line above: **$11.39** | together with the line above: **$25.06** |
| PostgreSQL Flexible Server B1ms | "B1MS" $0.017/hour; "Storage Data Stored" $0.115/GB-month × 32 GB = $3.68 | $8.20 (266 h) | $16.09 (730 h) |
| Service Bus Standard | "Standard Base Unit" $10/month; then $0.80 per million operations above 13 M | $10.00 | $11.00 |
| Container Registry Basic | "Basic Registry Unit" $0.1666/day | $5.07 | $5.07 |
| Log Analytics + Application Insights ingestion | First 5 GB/month free, then $2.30/GB; daily cap 0.5 GB | $0 | $7.00 |
| Monitoring of #96: availability test (13,133 runs), six log alert rules | "Standard Web Test Execution" $0.0005/run; "Alerts System Log Monitored at 5 Minute Frequency" $1.50, "... at 15 Minute Frequency" $0.50 ([quality attributes](../architecture/05-quality-attributes.md#what-the-slos-cost)) | $11.57 | $11.57 |
| Dead-letter alerts of #278: a metric alert with one time series per topic (21), a log alert rule every 15 minutes | "Alerts Metric Monitored" $0.10 per time series a month; "Alerts System Log Monitored at 15 Minute Frequency" $0.50 ([quality attributes](../architecture/05-quality-attributes.md#dead-letter-alerts)) | $2.60 | $2.60 |
| PostgreSQL schedule (two Logic Apps, about 90 runs a month) | "Consumption Built-in Actions": first 4,000 a month free | $0 | $0 |
| Key Vault, managed identities, action group e-mails, budget, workbook | "Operations" $0.03 per 10,000; e-mails: first 1,000 free; the rest no charge | < $0.01 | < $0.01 |
| Outbound data transfer | Within the free 100 GB/month | $0 | $1.00 |
| **Total** | | **≈ $49** | **≈ $79** |

**Revised range: $49–79/month**, up from $25–65 ($46–77 before the dead-letter alerts of #278). The difference is not
the compute: the contexts cost almost nothing when they scale to zero. It is the monitoring of #96 and #278 ($14.17, a
fixed cost), the BFF's one replica that the low case of the original estimate let scale to zero (about $10 at the idle
rate), and, in the high case, the BFF's active hours.
Two options move it:

- `AzureLandingZone:WarmContextsDuringDemoHours=true` keeps every context warm during weekday demo hours, so
  integration events are consumed at once instead of when a context next wakes: **+$42/month** (6 × 0.25 vCPU
  × 12 h × 21.7 days at the active rate, because a replica held above `minReplicas: 0` is never idle).
- If the BFF's replica does not qualify for idle billing (below 0.01 vCPU and 1,000 bytes/s, which its Service Bus
  listener may exceed), the high case rises by about **$24**.

The `demo` budget is therefore **$80/month** (guardrail 1; **$120** since the B2s server of [#272](#connection-budget-272)). The `dev` estimate above predates #96 and #97: the same
changes add about $22 to its typical case (monitoring and the BFF's replica) and the stop schedule, when turned on,
takes about $8 off.

**Cost guardrails** (implemented in #57 and #97, verified in M7):

1. **Budgets** per resource group with alerts at 50 %, 80 % and 100 % of actual spend and 100 % of forecast. The amount is the AppHost parameter `budget-monthly-usd` (default $100, used for `dev`; $50 before #272); the `demo` budget is set to **$120/month**, just above the high estimate with the B2s server (it was $75 before #96 added the monitoring and $80 before #272). Budgets alert; they do not stop spending. Implemented in #57 (`budget/` module in `infra/azure`); since #97 the alerts go to the environment's action group, the same `alert-email` as the SLO alerts, and to the resource group's Owners.
2. **Scale to zero by default.** Any `minReplicas > 0` needs a comment justifying it. Since #97 the six context APIs have `minReplicas: 0`; the BFF keeps 1, justified in `ConfigureScaleToZero` and in [cost guardrails](../deployment/azure.md#cost-guardrails-97).
3. **Stop schedule.** *Amended in #97:* not a scheduled GitHub Actions workflow (the project runs no scheduled workflows) but two Logic Apps in the environment's resource group (`postgres-schedule/`) that stop PostgreSQL when demo hours end and start it before they begin, with their own managed identities. Off by default (`postgres-auto-stop`), because a stopped server makes the demo and any deployment fail outside demo hours; `deploy.yml` and `spin-up.sh` start a stopped server first. Azure restarts a server stopped for 7 days; the weekday schedule re-stops it every evening.
4. **Log Analytics daily cap** and sampling in ServiceDefaults, so a noisy loop cannot run up ingestion charges.
5. **Teardown.** `scripts/azure/teardown.sh <env>` (#57) deletes the environment's resource group (`az group delete`, after force-deleting the Log Analytics workspace and the budget), then purges the soft-deleted Key Vault; `scripts/azure/deploy.sh <env>` recreates it with `aspire deploy`. #97 wraps both in manual `teardown.yml` (with a typed confirmation of the resource group) and `spin-up.yml` workflows, and adds `scripts/azure/spin-up.sh`, which starts PostgreSQL, checks the Key Vault and redeploys. The demo data is synthetic and reseeded, so teardown loses nothing (ADR-013).

### Connection budget (#272)

Added in #272, after the #91 load test exhausted the local PostgreSQL's connections at 200 observations a second
(`53300: sorry, too many clients already`, [quality attributes](../architecture/05-quality-attributes.md#measured)).

**The facts.** Each context API opens two Npgsql pools on its connection string, EF Core's and Wolverine's message
store; a migrator opens EF Core's and, while it creates the Wolverine tables, a second one; the BFF opens one. An
uncapped pool may grow to Npgsql's default `Maximum Pool Size` of **100** (connections idle for 300 s are closed;
[Npgsql connection string parameters](https://www.npgsql.org/doc/connection-string-parameters.html)). Wolverine 6
holds its leadership and agent locks as **session-level advisory locks on a dedicated connection** of the message
store's pool for as long as a node runs. A context API without `maxReplicas` may run **10** replicas per revision
([scale rules](https://learn.microsoft.com/azure/container-apps/scale-app#scale-definition)), and in multiple-revision
mode (#59) the previous revision keeps running until the deployment retires it. Azure reserves **15** connections per
Flexible Server; **B1ms** allows **50**, so **35** for users, **B2s** **429**, so **414**
([limits](https://learn.microsoft.com/azure/postgresql/configure-maintain/concepts-limits#maximum-connections)). The
built-in **PgBouncer is not available on Burstable** servers
([PgBouncer](https://learn.microsoft.com/azure/postgresql/connectivity/concepts-pgbouncer#limitations)) and runs in
transaction mode, which hands a session's advisory locks to whichever client gets the server connection next.

**The options** (compute only, East US retail, "B1MS", "B2S" and "2 vCore" Ddsv5 meters, retrieved 2026-12-05):

| Option | User connections | Compute, 730 h | Verdict |
|---|---|---|---|
| B1ms with pool caps | 35 | $12.41 | Too small. Six APIs × two pools × at least 3 connections each (one held by Wolverine's lock, one for its durability agent, one for the inbox and outbox; EF Core's pool needs as many for concurrent requests) is 36 for one replica of one revision, before the BFF, a deployment's second revision and a migration job |
| B1ms with a higher `max_connections` | up to the memory | $12.41 | Microsoft advises against raising it on a small server: every connection costs memory, and 2 GiB is little |
| Built-in PgBouncer | thousands of clients | $129.94 (General Purpose D2ds_v5, the cheapest tier with it) | Ten times the cost, and its transaction pooling breaks Wolverine's session-level advisory locks |
| **B2s with pool caps** | **414** | **$49.64** | **Chosen**: the next Burstable size; the pools fit with room for replicas and a deployment |

**Decision.** Burstable **B2s** (`CareBridgePostgresConnectionBudget.ServerSkuName`), a `Maximum Pool Size` on every
pool through its connection string (set in the AppHost, so it is in the generated Bicep), and `maxReplicas: 2` on the
context APIs. The budget counts the worst case, a deployment with both revisions of every app running and its largest
migration job:

| Who | Count | Pools | `Maximum Pool Size` | Connections |
|---|---|---|---|---|
| Context APIs | 6 apps × 2 revisions × 2 replicas | 2 (EF Core, Wolverine) | 7 | 336 |
| BFF | 1 app × 2 revisions × 1 replica | 1 (EF Core) | 20 | 40 |
| Migration job | one at a time, one replica | 2 (EF Core, Wolverine's tables) | 5 | 10 |
| Demo reset job (#99, added later) | one replica, counted in full | 1 per database, 7 databases | 1 | 7 |
| Operators (psql, pg_dump) | reserved | | | 10 |
| **Total** | | | | **403 ≤ 414** (396 before #99) |

Before #272 the same worst case was 24,270 connections (six APIs × 2 revisions × 10 replicas × 2 pools × 100, the BFF's
2 × 30, a migrator's 2 × 100 and the operators). `AppHostPostgresConnectionBudgetTests` recomputes the table from the
publish model and the committed SKU and fails when it exceeds the SKU's user connections. The caps apply in run mode as
well, so the #91 performance tests run against the same pools per replica; they still meet every budget
([quality attributes](../architecture/05-quality-attributes.md#measured)).

**Cost.** B2s costs $0.068 an hour against B1ms's $0.017: **+$37.23** a month always on (PostgreSQL line $16.09 →
$53.32), **+$13.57** with the stop schedule's 266 hours ($8.20 → $21.77). The revised `demo` estimate of #97 becomes
**≈ $63–116/month** (from $49–79, with the #278 dead-letter alerts), and the `demo` budget **$120/month**. For `dev`, the typical case with PostgreSQL
always on becomes about $90 and the upper bound about $127, so the default of `budget-monthly-usd` rises from $50 to
**$100**; the stop schedule takes about $32 off.

### Kubernetes readiness (stretch, M9)

Kubernetes stays a credible option without being paid for. Issue #116 adds the Aspire Kubernetes hosting integration (`AddKubernetesEnvironment`), commits the generated Helm chart under `deploy/kubernetes`, and deploys it to a **kind** cluster in CI with the `@smoke` tests. Moving to AKS later would change:

- **Identity:** ACA managed-identity assignment becomes **AKS Workload Identity** (federated credential per Kubernetes service account). Application code is unchanged because it uses `DefaultAzureCredential`.
- **Ingress:** ACA's built-in ingress and managed TLS are replaced by an ingress controller or Gateway API implementation (for example the AKS application routing add-on) plus certificate management.
- **Scaling:** ACA scale rules become **KEDA** `ScaledObject`s (AKS KEDA add-on) with Service Bus scalers authenticated through workload identity; migration jobs become Kubernetes `Job`s.
- **Operations:** node pools, cluster upgrades and Container Insights become the maintainer's responsibility.

## Consequences

**Positive:**

- Idle cost drops from an always-on cluster to a database and a few fixed meters (an estimated $25–65/month instead of $240–300).
- One command path (`aspire deploy`) from the same AppHost that runs locally; the Bicep is generated, committed, drift-checked and reviewable.
- Passwordless end to end: managed identities for apps and jobs, Entra auth for PostgreSQL and Service Bus, OIDC for GitHub Actions. No secret rotation runbook is needed for Azure access.
- KEDA-based event scaling is still demonstrated, through ACA scale rules on Service Bus depth.

**Negative:**

- **Cold starts.** A scaled-to-zero app takes seconds to start; the first click on an idle demo is slow. Mitigation: keep only the BFF warm, and show a loading state in the SPA.
- **Background work needs a running replica.** Wolverine durable agents, scheduled messages and the outbox relay run only while a replica is up. Contexts with timers (milestone scans, task SLAs) either keep `minReplicas: 1` or trigger work from scheduled ACA jobs; this is decided per context in M3–M5.
- **Less control than Kubernetes.** No network policies, namespaces, sidecars or custom admission control; the Kubernetes story moves to the M9 kind validation.
- **Burstable PostgreSQL** runs on CPU credits; a long load test can exhaust them. k6 runs target `dev` with a temporary scale-up (M7).
- **ADR-002 and ADR-007 are superseded**, and the legacy `docs/architecture/azure-architecture.md` and `kubernetes-architecture.md` become historical. Their archival is already scoped in [#106](https://github.com/artemsemdev/CareBridge/issues/106).

## Alternatives Considered

**AKS (ADR-002):** It gives full Kubernetes depth, but even with the Free control-plane tier the system node pool runs around the clock. v0.6 estimated $240–300/month, and the cluster needs upgrades, ingress, certificate and KEDA operations from a single maintainer. Rejected for the demo; kept as M9 stretch validated on kind.

**Azure App Service:** It is mature and Aspire can target it, but the integration is in preview, its default plan (Premium P0v3) bills continuously with no scale to zero, and every app must expose an external endpoint, which conflicts with internal-only services behind the BFF. Rejected.

**Azure Static Web Apps + Functions:** It suits the SPA, but the contexts are long-running Wolverine services with an outbox, SignalR goes through the BFF, and YARP is the gateway. Rewriting them as functions would split the hosting model and diverge from the Aspire app model that runs locally. Rejected.

**Other clouds or Fly.io:** Google Cloud Run offers a similar scale-to-zero model and Fly.io is cheap for small apps, but CareBridge's positioning is Azure-native (Service Bus, Entra External ID, Azure Monitor, managed identity), and Aspire's managed-cloud integrations are deepest on Azure. Rejected.

## References

- [Billing in Azure Container Apps](https://learn.microsoft.com/azure/container-apps/billing): Consumption meters, free grant, no charge at zero replicas, jobs billed at the active rate, management meter for private endpoints and planned maintenance.
- [Azure Container Apps pricing](https://azure.microsoft.com/pricing/details/container-apps/) and [Azure Retail Prices API](https://learn.microsoft.com/rest/api/cost-management/retail-prices/azure-retail-prices)
- [Set scaling rules in Azure Container Apps](https://learn.microsoft.com/azure/container-apps/scale-app): default HTTP rule with min 0 replicas, custom KEDA rules, managed identity authentication for Service Bus scalers.
- [Jobs in Azure Container Apps](https://learn.microsoft.com/azure/container-apps/jobs): manual, scheduled and event-driven triggers.
- [Managed identities in Azure Container Apps](https://learn.microsoft.com/azure/container-apps/managed-identity) and [Aspire: customize Azure resources and role assignments](https://aspire.dev/integrations/cloud/azure/customize-resources/)
- [Aspire: deploy to Azure Container Apps (`aspire deploy`)](https://aspire.dev/deployment/azure/container-apps/), [Deploy to Azure: authentication and GitHub Actions with OIDC](https://aspire.dev/deployment/azure/), [Environments (`--environment`)](https://aspire.dev/deployment/environments/) and [Detect output drift](https://aspire.dev/deployment/output-diffing/)
- [Aspire: Azure Developer CLI, supported but no longer the recommended default](https://aspire.dev/deployment/azure/azure-developer-cli/)
- [Azure Database for PostgreSQL pricing](https://azure.microsoft.com/pricing/details/postgresql/flexible-server/), [stop/start a server](https://learn.microsoft.com/azure/postgresql/configure-maintain/how-to-stop-server), [backup storage cost](https://learn.microsoft.com/azure/postgresql/backup-restore/concepts-backup-restore#backup-storage-cost), [supported versions](https://learn.microsoft.com/azure/postgresql/configure-maintain/concepts-supported-versions), [Microsoft Entra authentication](https://learn.microsoft.com/azure/postgresql/security/security-entra-concepts)
- [Service Bus pricing](https://azure.microsoft.com/pricing/details/service-bus/), [Service Bus FAQ: Standard base charge per subscription](https://learn.microsoft.com/azure/service-bus-messaging/service-bus-faq#pricing)
- [Container Registry pricing](https://azure.microsoft.com/pricing/details/container-registry/), [Key Vault pricing](https://azure.microsoft.com/pricing/details/key-vault/), [Azure Monitor pricing](https://azure.microsoft.com/pricing/details/monitor/), [Azure Monitor Logs cost calculations](https://learn.microsoft.com/azure/azure-monitor/logs/cost-logs)
- [Aspire: deploy to Kubernetes](https://aspire.dev/deployment/kubernetes/), [Helm charts](https://aspire.dev/deployment/kubernetes/helm-charts/) and [Aspire: deploy to Azure App Service (preview)](https://aspire.dev/deployment/azure/app-service/)
