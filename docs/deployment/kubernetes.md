# Kubernetes (Helm Chart on kind)

**Document type:** Deployment reference
**Status:** Living document. The chart is generated and validated in CI and deployed to a throwaway kind cluster by the Kubernetes workflow. It is not deployed to any hosted cluster; [What changes on AKS](#what-changes-on-aks) is a design note, not something this project runs.
**Last updated:** 2026-12-06
**Related:** [Azure landing zone](azure.md) (the Azure Container Apps target of the same AppHost), [ADR-017](../decisions/017-azure-container-apps-hosting.md) (why Container Apps and not AKS), [ADR-002](../decisions/002-azure-kubernetes-service.md) (the superseded v0.6 AKS decision), [CI/CD pipeline](ci-cd.md#kubernetes-workflow), [#116](https://github.com/artemsemdev/CareBridge/issues/116)

---

CareBridge runs in Azure Container Apps ([ADR-017](../decisions/017-azure-container-apps-hosting.md)), and the same
Aspire AppHost can also describe it for Kubernetes. `aspire publish` with the publish target `Kubernetes` writes a Helm
chart instead of the Azure Bicep. The chart is committed in [`deploy/kubernetes/chart`](../../deploy/kubernetes/chart),
checked for drift on every pull request, and installed on a [kind](https://kind.sigs.k8s.io/) cluster in CI, where the
Playwright `@smoke` tests run against it.

## How the chart is produced

The AppHost reads `AppHost:PublishTarget` (`appsettings.json`, default `Azure`). In publish mode with `Kubernetes`, it
adds a Kubernetes environment (`AddKubernetesEnvironment`, package `Aspire.Hosting.Kubernetes`) before anything else and
models the infrastructure as what the cluster provides, not as Azure resources:

| | Azure target (default) | Kubernetes target |
|---|---|---|
| PostgreSQL | Azure Database for PostgreSQL Flexible Server, Entra authentication | A server outside the chart: the parameters `postgres-host`, `postgres-username` and the secret `postgres-password` |
| Service Bus | Service Bus namespace, managed identities | A connection string, the secret `messaging`: the namespace or the emulator |
| Identity provider | Microsoft Entra External ID | Keycloak with the CareBridge realm: the parameter `keycloak-authority` and the BFF's client secret `keycloak-bff-secret` |
| E-mail | Azure Communication Services | SMTP, the secret `mailpit` (`Endpoint=smtp://host:port`) |
| Migrators | Container Apps jobs | Kubernetes Jobs, Helm `pre-install` and `pre-upgrade` hooks |
| Not in the target | | The SPA dev server (the BFF's image serves the SPA build), the demo reset, the device simulator, everything Azure (Key Vault, Log Analytics, Application Insights, budget) |

```bash
scripts/ci/verify-kubernetes-manifests.sh --update   # AppHost__PublishTarget=Kubernetes aspire publish into deploy/kubernetes/chart
git diff -- deploy/kubernetes/chart                  # review, then commit with the AppHost change
```

The switch changes nothing for the Azure target: `infra/azure` is byte-identical with and without it
([drift check](azure.md#drift-check)). The CareBridge.Hosting helpers check `IsKubernetesTarget()` and then:

- publish every migrator as a `batch/v1` Job (`PublishAsKubernetesJob`): one attempt (`backoffLimit: 0`) within the
  migration timeout, `restartPolicy: Never`, a Helm hook with weight 0 and `before-hook-creation`; its ConfigMap and
  Secret are hooks with weight -10, so they exist first. Helm runs the Jobs and waits for them before it installs or
  upgrades the APIs, so an API never starts against an old schema, as the migration jobs do before a new revision in
  Azure ([#59](https://github.com/artemsemdev/CareBridge/issues/59)). Aspire 17's publisher has no Job type, so the
  hosting library adds one (`KubernetesJob`);
- give the context APIs and the BFF a readiness probe on `/health/ready`, a liveness probe on `/health/live` and a
  startup probe on `/health/live` that allows five minutes before the liveness probe applies (`WithKubernetesProbes`),
  so a Service sends traffic only to a ready pod, `helm install --wait` waits for it, and a slow start on a busy node
  is not restarted;
- run every app and migrator, and the Aspire dashboard, under the restricted security context
  (`WithKubernetesRestrictedSecurity`, [security context](#security-context));
- keep only the portable name of each database connection string (`ConnectionStrings__care_management_db`), which every
  service reads ([connection budget](../developer/data-access.md)); the pool caps stay as in the other targets;
- write `servicebus-emulator-config.json` next to the chart: the topics and one subscription per consumer, from the
  same `AddCareBridgeIntegrationEvent` declarations the Azure target turns into Service Bus resources. The kind
  deployment mounts it into the emulator; it is not part of a Helm release.

### Security context

Every Deployment and Job of the chart meets the restricted
[Pod Security Standard](https://kubernetes.io/docs/concepts/security/pod-security-standards/), the hardening the image
smoke tests already run each image with ([`container-images.sh`](../../scripts/ci/container-images.sh)):
`runAsNonRoot` (the images run as the numeric user 1654, as does the Aspire dashboard's), no privilege escalation, every
Linux capability dropped, the `RuntimeDefault` seccomp profile, no service account token, and a read-only root
filesystem with an `emptyDir` on `/tmp`. The AppHost sets it through `PublishAsKubernetesService`, so the chart carries
it without a hand edit, and Trivy's misconfiguration scan ([`trivy-fs`](ci-cd.md#trivy)) accepts no finding in it.

The kind dependencies are hardened as far as their images allow: every container runs as a non-root user without
privilege escalation and with the `RuntimeDefault` seccomp profile; PostgreSQL (as its `postgres` user, 999), Mailpit
(as `nobody`), the Service Bus emulator and the TLS edge also drop every capability and run on a read-only root
filesystem with `emptyDir` volumes where they write. Keycloak's development server rebuilds itself into
`/opt/keycloak/lib` when it starts and SQL Server does not start on a read-only root filesystem, so those two keep a
writable one, which `.trivyignore.yaml` accepts for `deploy/kubernetes/kind/dependencies.yaml` only; SQL Server also
keeps `NET_BIND_SERVICE`, the file capability of its `sqlservr` binary, without which it does not start.

### What is in the chart

```text
deploy/kubernetes/
  chart/                          generated: never edit by hand
    Chart.yaml values.yaml        chart carebridge; every value a deployment sets is empty in values.yaml
    servicebus-emulator-config.json
    templates/<api>/              config.yaml, deployment.yaml, secrets.yaml, service.yaml: the six context APIs and the BFF
    templates/<api>-migrator/     config.yaml, job.yaml, secrets.yaml: their migrators
    templates/k8s-dashboard/      the Aspire dashboard, which every app sends its OpenTelemetry data to
  kind/                           hand-written: the kind cluster, its dependencies and the BFF's TLS edge
    cluster.yaml dependencies.yaml edge.yaml
```

The chart holds CareBridge's own workloads and nothing it depends on. PostgreSQL, the identity provider, the message
broker, the SMTP server and the TLS edge differ between a laptop and a managed cluster, so a deployment provides them
and points the chart at them through its values. Every workload runs one replica, as generated; the chart has no
resource requests or limits, no NetworkPolicies and no Ingress.

### Values a deployment sets

Aspire writes the parameters per resource (`config.<resource>.*`, `secrets.<resource>.*`, `parameters.<resource>.*`).
A deployment sets, for every resource that has them:

| Value | Example on kind |
|---|---|
| `parameters.<resource>.<resource>_image` | `carebridge-bff:kind` (the image built from this checkout) |
| `config.<resource>.postgres_host`, `postgres_username` | `postgres`, `postgres` |
| `config.<resource>.keycloak_authority` | `http://keycloak:8080/realms/carebridge` |
| `config.notifications.bff_url` | `https://localhost:7100` (the links in e-mails) |
| `secrets.<resource>.postgres_password` | generated |
| `secrets.<resource>.audit_db_runtime_password` | generated: the audit API's own login (#84), which its migrator creates |
| `secrets.bff.keycloak_bff_secret` | generated, the same as in the realm |
| `secrets.<resource>.messaging` | the emulator's connection string |
| `secrets.notifications.mailpit` | `Endpoint=smtp://mailpit:1025` |

The other empty values of `values.yaml` (`ConnectionStrings__*`, `HTTP_PORTS`, `services__*`) are composed by the
templates. [`scripts/ci/kind-deploy.sh`](../../scripts/ci/kind-deploy.sh) writes the values file and fails when the
chart has an empty value it does not know, so a new AppHost parameter cannot deploy empty.

### Drift check

[`scripts/ci/verify-kubernetes-manifests.sh`](../../scripts/ci/verify-kubernetes-manifests.sh) (CI job
`kubernetes-chart`) runs `aspire publish` with `AppHost__PublishTarget=Kubernetes` into a temporary folder, compares it
with `deploy/kubernetes/chart` (`diff -ru`) and fails with the diff when they differ. It then runs `helm lint --strict`
and renders the chart with the kind deployment's values (placeholder secrets) and validates every object, and the kind
manifests, against the Kubernetes 1.37 schemas with `kubeconform -strict`. Helm and kubeconform are downloaded at pinned
versions and checked against their SHA-256 by [`scripts/ci/kubernetes-tools.sh`](../../scripts/ci/kubernetes-tools.sh).
No cluster and no credentials are needed. `AppHostKubernetesPublishTests` (CI job `unit-tests`) checks the publish
model and the committed chart: no Azure resource and no dependency container in the model, no secret in the chart, every
migrator a hook Job that runs once, every app with both probes, every workload under the restricted security context,
a subscription for every topic of the emulator's configuration.

## Running it on kind

[`scripts/ci/kind-deploy.sh`](../../scripts/ci/kind-deploy.sh) deploys the chart to a local kind cluster. It needs
Docker, the .NET SDK, Python 3 and OpenSSL; kind, Helm and kubectl are downloaded at pinned versions. The BFF ends up on
`https://localhost:7100` and Keycloak on `http://localhost:7180`, so stop a running AppHost first.

```bash
(cd src/Frontend && pnpm install --frozen-lockfile && pnpm build)   # the BFF's image contains the SPA
scripts/ci/kind-deploy.sh cluster     # kind create cluster (deploy/kubernetes/kind/cluster.yaml)
scripts/ci/kind-deploy.sh images      # every image of the chart, built from source and loaded with kind load
scripts/ci/kind-deploy.sh deploy      # dependencies, helm upgrade --install --wait, TLS edge
cd tests/e2e && set -a && . ../../artifacts/kind/e2e.env && set +a && pnpm test:smoke
scripts/ci/kind-deploy.sh logs        # every pod's log, the events and the release status (artifacts/kind/logs)
scripts/ci/kind-deploy.sh delete      # removes the cluster
```

1. **Cluster.** One node at a pinned Kubernetes version (kind's node image by digest). Two NodePorts are published on
   the host's loopback interface only: 30100 as port 7100 (the TLS edge) and 30180 as port 7180 (Keycloak).
2. **Images.** Nothing of CareBridge is pulled from a registry: every image the chart names (the six APIs, the BFF and
   their migrators) is built with [`scripts/ci/container-images.sh`](../../scripts/ci/container-images.sh)
   (`dotnet publish -t:PublishContainer`, the same images as the [images workflow](container-images.md)), tagged
   `kind` and loaded into the node with `kind load docker-image`. On Apple silicon they are built for `linux-arm64`.
3. **Dependencies.** [`deploy/kubernetes/kind/dependencies.yaml`](../../deploy/kubernetes/kind/dependencies.yaml) runs
   the containers `aspire run` runs, at the same images: PostgreSQL 18, Keycloak 26.8 importing
   `infra/keycloak/carebridge-realm.json`, the Service Bus emulator with its SQL Server (Azure SQL Edge on an arm64
   node, as in the AppHost) and Mailpit, hardened as their images allow ([security context](#security-context)). They
   keep no persistent volume, so every deployment starts empty. The emulator is restarted by its startup probe when it
   is not healthy within five minutes, as the AppHost's watchdog does
   ([#276](https://github.com/artemsemdev/CareBridge/issues/276)).
4. **Chart.** `helm upgrade --install --wait --timeout 20m`: the migrators run as hooks, then Helm waits until every API
   and the BFF are ready (their database and broker reachable).
5. **TLS edge.** [`deploy/kubernetes/kind/edge.yaml`](../../deploy/kubernetes/kind/edge.yaml): nginx (unprivileged)
   terminates TLS with the ASP.NET Core development certificate and proxies to `bff-service:8080` with
   `X-Forwarded-Proto: https`, the browser's `Host` and the WebSocket upgrade of the live-update hub. The BFF needs
   HTTPS: its session cookie is a `__Host-` cookie and its CSP upgrades insecure requests. It honors the forwarded
   headers as it does behind Container Apps' ingress (`ASPNETCORE_FORWARDEDHEADERS_ENABLED`).

### Identity on kind

The browser and the services reach Keycloak at different addresses. Keycloak's front-end URL is
`http://localhost:7180` (`KC_HOSTNAME`), which is the issuer of every token, and the BFF and the APIs use the authority
`http://keycloak:8080/realms/carebridge` inside the cluster. With `KC_HOSTNAME_BACKCHANNEL_DYNAMIC=true`, the discovery
document they read names the in-cluster address for the token and key endpoints and keeps the browser's issuer, so the
issuer check passes without configuring an issuer. Plain HTTP to Keycloak is allowed explicitly
(`Bff__RequireHttpsMetadata=false`, `CareBridge__Security__AllowHttpMetadata=true`), as with the local Keycloak
container. The realm's BFF redirect URI is `https://localhost:7100/signin-oidc`, the same as with `aspire run`.

The apps run in the `Production` environment, as in Azure. The one-click demo sign-in exists only in `Development`
([#100](https://github.com/artemsemdev/CareBridge/issues/100)), so its `@smoke` test is skipped on kind and the
personas sign in through Keycloak's form.

### Secrets

No password, client secret or key is in the repository or the chart. `kind-deploy.sh deploy` generates every one when
it runs (`openssl rand`): the PostgreSQL and SQL Server passwords, the Keycloak administrator's, the BFF's client
secret, the audit login's password, the four persona passwords and the machine clients' secrets that the realm file
reads. They go into the cluster's Secrets, into the Helm values file `artifacts/kind/values.json` and, for the E2E
tests, the persona passwords into `artifacts/kind/e2e.env`; the list of generated values is kept in
`artifacts/kind/generated-secrets` (all gitignored and readable by the owner only, removed by `delete`). In GitHub Actions every generated value is masked in the log. `kind-deploy.sh logs` replaces every generated
value with `***` in the files it collects, because a container may log what it was given (the Service Bus emulator
prints its SQL Server connection string, password included). The emulator's key is its documented, fixed development
key (`SAS_KEY_VALUE`), which is not a secret.

## Kubernetes workflow

[`.github/workflows/kubernetes.yml`](../../.github/workflows/kubernetes.yml), job `kind-smoke`, runs
`kind-deploy.sh cluster`, `images` and `deploy` on `ubuntu-latest`, then `pnpm test:smoke` in `tests/e2e` with
`E2E_BASE_URL=https://localhost:7100` and the generated persona passwords, the same suite `e2e-smoke` runs against the
AppHost and the deploy workflow runs against Azure. It always uploads the Playwright report and the cluster's logs as
the `kind-smoke` artifact (not the generated passwords) and deletes the cluster. It runs on pull requests that change
`deploy/kubernetes/**`, `src/AppHost/**`, `infra/keycloak/**`, its scripts or itself, and on manual dispatch; never on
a schedule. Details: [CI/CD pipeline](ci-cd.md#kubernetes-workflow).

## What changes on AKS

The chart is the part that carries over; what kind provides around it does not. For Azure Kubernetes Service, these
are the changes, none of which exist in this repository:

| Concern | kind (this repository) | AKS |
|---|---|---|
| Azure credentials | Passwords and connection strings in Secrets | [Microsoft Entra Workload ID](https://learn.microsoft.com/azure/aks/workload-identity-overview): a user-assigned managed identity per workload with a federated credential for its service account, the label `azure.workload.identity/use: "true"` on the pods and the annotation `azure.workload.identity/client-id` on the service account. PostgreSQL with Entra authentication and Service Bus with Data Sender and Receiver roles, as the Azure target already grants ([Azure landing zone](azure.md#local-and-azure-from-one-apphost)); the connection strings carry no password or key. `CareBridgeAzureCredential` creates a `ManagedIdentityCredential` when `AZURE_CLIENT_ID` is set; the workload identity webhook sets `AZURE_CLIENT_ID`, `AZURE_TENANT_ID` and `AZURE_FEDERATED_TOKEN_FILE`, so it would have to create a `WorkloadIdentityCredential` when the token file is set |
| Remaining secrets | Kubernetes Secrets from the values file | The BFF's client secret in Key Vault, mounted with the Key Vault provider for the Secrets Store CSI driver through the BFF's workload identity, instead of the Container Apps Key Vault reference; the BFF's Data Protection key ring wrapped with the Key Vault key (`Bff__DataProtection__KeyVaultKeyUri`, as in Azure; on kind the key ring is stored in its database unwrapped) |
| Live updates | One BFF replica | The same: the BFF hosts SignalR and reads its live-update subscription as a competing consumer, so more replicas would split the events between them, the reason the Azure target caps it at one replica; Azure SignalR Service would remove that limit ([ADR-020](../decisions/020-live-updates-signalr-in-the-bff.md)) |
| PostgreSQL, Service Bus, e-mail | Containers in the cluster | Azure Database for PostgreSQL Flexible Server, a Service Bus namespace whose topics and subscriptions come from the Azure target's model (`infra/azure/messaging`), Azure Communication Services Email; the containers, the emulator configuration and Mailpit go away |
| Identity provider | Keycloak in the cluster | Microsoft Entra External ID, as in Azure ([identity](../architecture/identity.md)); `keycloak-authority` becomes the tenant's authority and the APIs get the issuer and audiences the Azure target configures |
| Ingress and TLS | nginx with the development certificate on a NodePort | An ingress controller in front of `bff-service` only: [Application Gateway for Containers](https://learn.microsoft.com/azure/application-gateway/for-containers/overview) or the [application routing add-on](https://learn.microsoft.com/azure/aks/app-routing) (managed NGINX) with a certificate from Key Vault and a real host name, which becomes the BFF URL in the identity provider's redirect URIs. The forwarded headers stay as they are |
| Scaling | One replica each | [KEDA](https://learn.microsoft.com/azure/aks/keda-about) (the AKS add-on): the context APIs scale on the backlog of their Service Bus subscriptions (the `azure-servicebus` scaler, authenticated with workload identity) and on HTTP load, with resource requests and limits added to the Deployments. The BFF stays at one replica (see live updates above) |
| Images | Built on the runner and loaded with `kind load` | Pulled from Azure Container Registry, attached to the cluster (`AcrPull` for the kubelet identity); the attested images from GHCR can be imported by digest ([container images](container-images.md)) |
| Telemetry | The Aspire dashboard in the chart | Azure Monitor: the OpenTelemetry exporter to Application Insights the Azure target configures, or the managed Prometheus and Container insights of AKS; the dashboard would be disabled (`WithDashboard(false)`) |
| Network | Flat | NetworkPolicies (Azure CNI powered by Cilium): only the ingress reaches the BFF, only the BFF reaches the APIs, and the APIs reach only PostgreSQL and Service Bus |
| Migrations | Helm hook Jobs | The same hook Jobs, with their own identities and database roles, as the migration jobs in Azure |

## What is verified, and what is not

| Check | Where | What it proves |
|---|---|---|
| Drift, `helm lint`, kubeconform | `scripts/ci/verify-kubernetes-manifests.sh`, CI job `kubernetes-chart` | `deploy/kubernetes/chart` is exactly what the AppHost generates, lints, and renders valid Kubernetes 1.37 objects with the deployment's values; the kind manifests are valid too |
| Publish model and chart | `AppHostKubernetesPublishTests`, CI job `unit-tests` | No Azure resource in the Kubernetes target, no secret in the chart, migrators as hook Jobs, probes on every app, the restricted security context on every workload |
| Azure unchanged | `scripts/ci/verify-azure-infra.sh`, CI job `azure-infra` | The publish target switch leaves `infra/azure` byte-identical |
| Misconfiguration scan | `trivy.yml`, job `trivy-fs` | No HIGH or CRITICAL Kubernetes misconfiguration in the chart; in the kind manifests, only the accepted writable root filesystems |
| Deployment and `@smoke` | `kubernetes.yml`, job `kind-smoke` | The chart installs on a fresh cluster: every migrator completes, every API and the BFF become ready, and the personas sign in through Keycloak and use the app through the BFF over HTTPS |

Not verified: AKS itself, and everything in [What changes on AKS](#what-changes-on-aks); more than one replica; an
upgrade of an existing release (`helm upgrade` with changed migrations), which the smoke test does not do; the Aspire
dashboard in the cluster beyond receiving the telemetry.
