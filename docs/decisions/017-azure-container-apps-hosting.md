# ADR-017: Host on Azure Container Apps via `aspire deploy`; Defer AKS

**Status:** Accepted
**Date:** 2026-12-02
**Deciders:** Solution architect
**Supersedes:** [ADR-002](002-azure-kubernetes-service.md), [ADR-007](007-workload-identity.md)
**Related:** [Rewrite plan](../v2/rewrite-plan.md), [ADR-013](013-strangler-fig-rewrite.md), [#29](https://github.com/artemsemdev/CareBridge/issues/29), [#57](https://github.com/artemsemdev/CareBridge/issues/57), [#59](https://github.com/artemsemdev/CareBridge/issues/59), [#97](https://github.com/artemsemdev/CareBridge/issues/97), [#116](https://github.com/artemsemdev/CareBridge/issues/116)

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
| Compute | One ACA environment (workload profiles, **Consumption profile only**). One container app per bounded context plus the BFF. `minReplicas: 0` wherever possible; HTTP apps scale on requests, message consumers scale on queue/subscription depth through the KEDA `azure-servicebus` scale rule authenticated with managed identity. |
| Jobs | EF Core migration bundles run as **ACA jobs** (manual trigger) before a new revision receives traffic (#59). Periodic work that must run while everything is scaled to zero uses scheduled ACA jobs. |
| Images | Azure Container Registry, Basic. Pulled with managed identity, no admin user. |
| Data | **Azure Database for PostgreSQL Flexible Server**, Burstable **B1ms**, PostgreSQL 18, 32 GiB storage, one server with a database per context. **Microsoft Entra authentication only**; no password-bearing connection strings (#60). |
| Messaging | **Azure Service Bus Standard** (topics and subscriptions; Wolverine transport per ADR-016). |
| Secrets | Azure Key Vault (Standard, RBAC mode) for the few secrets that cannot be replaced by identity, such as the OIDC client secret (ADR-018). |
| Observability | One Log Analytics workspace + workspace-based Application Insights; OpenTelemetry exporters from ServiceDefaults. |
| Identity | **User-assigned managed identities, one per container app and job** (Aspire's default since 9.2), each with least-privilege role assignments. Code uses `DefaultAzureCredential`, so nothing changes between local, CI and Azure. |

**Provisioning:** the Bicep that `aspire publish --environment <name>` generates from the AppHost is **committed under `infra/`** and reviewed like code; CI runs Aspire's output-diffing check so the committed files cannot drift from the AppHost. Customizations (budgets, tags, Entra-only auth, log caps) live in that Bicep or in the AppHost's `ConfigureInfrastructure` callbacks, never as portal changes.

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

**Cost guardrails** (implemented in #57 and #97, verified in M7):

1. **Budgets** per resource group with alerts at 50 %, 80 % and 100 % of actual spend and 100 % of forecast. The `demo` budget starts at **$75/month**, just above the high estimate. Budgets alert; they do not stop spending.
2. **Scale to zero by default.** Any `minReplicas > 0` needs a comment justifying it.
3. **Stop schedule.** A scheduled GitHub Actions workflow (OIDC) stops PostgreSQL outside demo hours and starts it again. Azure restarts a stopped server automatically after 7 days, so the schedule must keep re-stopping it.
4. **Log Analytics daily cap** and sampling in ServiceDefaults, so a noisy loop cannot run up ingestion charges.
5. **Teardown.** A manual `teardown.yml` workflow deletes the environment's resource group (`az group delete`, then purges the soft-deleted Key Vault), and `spin-up.yml` recreates an environment from `infra/`. The demo data is synthetic and reseeded, so teardown loses nothing (ADR-013).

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
