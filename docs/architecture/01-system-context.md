# 01 · System Context

**Document type:** Architecture: C4 level 1
**Status:** Living document, checked against the code of v2.0.0
**Last updated:** 2026-12-06

Who uses CareBridge, what it does for them, and which systems outside it it depends on. The containers inside the box
are in [02 · Containers](02-containers.md).

![System context: four personas use CareBridge through the browser; CareBridge depends on an identity provider, an e-mail service, simulated home devices and a telemetry backend](../images/architecture/system-context.png)

*[Interactive diagram](../diagrams/architecture/system-context.architecture.html) · [dark theme](../images/architecture/system-context-dark.png)*

---

## The system

CareBridge coordinates the follow-up of patients after a hospital discharge: a care coordinator takes a patient in,
the patient's care plan is activated from a template for the diagnosis, home readings are graded by rules, abnormal
readings and missed milestones raise alerts, alerts become tasks and notifications, and every change is audited and
counted on a dashboard. The domain is in the [domain overview](../product/domain-overview.md).

It is a portfolio reference implementation:

- **Synthetic data only** ([ADR-010](../decisions/010-synthetic-data-only.md)): the demo caseload, the readings and the
  personas are generated; no real patient data is supported.
- **Runs locally** with one command, `aspire run`, from the Aspire AppHost
  ([`src/AppHost/CareBridge.AppHost/AppHost.cs`](../../src/AppHost/CareBridge.AppHost/AppHost.cs)), which starts every
  container below and its local stand-ins for the cloud services ([local development](../developer/local-development.md)).
- **Azure is a reference, never a deployment.** The same AppHost generates the Azure Container Apps Bicep in
  [`infra/azure`](../../infra/azure), which CI compiles, lints and checks for drift; this project never deploys it
  ([ADR-017](../decisions/017-azure-container-apps-hosting.md), [Azure landing zone](../deployment/azure.md#a-reference-not-a-deployment)).

## People

Four personas, one application role each ([ADR-018 §4](../decisions/018-identity-oidc-bff.md)). The identity provider
issues roles only; the permissions each role grants are code
([`RolePermissions.cs`](../../src/BuildingBlocks/CareBridge.BuildingBlocks.Security/RolePermissions.cs)), enforced by
every context API and shown to the SPA by the BFF's `/bff/user`.

| Persona (local account) | Role | What they do in CareBridge |
|---|---|---|
| Cora, care coordinator (`cora`) | `CareCoordinator` | Takes patients in (opens cases), works the care plan's milestones, records readings, triages alerts, works and assigns tasks, coordinates appointments, reads the dashboard; receives alert and missed-appointment notifications |
| Dr. Lee, clinician (`dr.lee`) | `Clinician` | Reads cases, tasks and the dashboard, records readings, triages alerts, completes and skips milestones; receives escalations of unacknowledged critical alerts |
| Omar, operations manager (`omar`) | `OpsManager` | Reads the caseload, the alert queue and the tasks, reassigns tasks, reads the dashboard and the audit log; receives escalations |
| Ava, compliance auditor (`ava`) | `Auditor` | Reads, verifies and exports the audit log; sees no clinical screens |

All four use the same single-page application in a browser; it shows each one only the screens and actions their
permissions allow (`src/Frontend/src/shared/layout/navigation.ts`). The `admin.config` and `admin.demo-reset`
permissions exist in the matrix, but no API requires them yet: the configuration screen (`/admin`) is a placeholder, and
the templates, rules and routing are configuration files.

In a local demo run the SPA's signed-out landing page shows a card per persona with a one-click sign-in, a persona
switcher in the user menu, a short product tour per role and a persistent "synthetic data" banner (#100). The
one-click sign-in still goes through the identity provider: the BFF runs the usual authorization code flow and fills
in Keycloak's login form with the persona's generated password; it is never enabled in the Azure templates
([ADR-018](../decisions/018-identity-oidc-bff.md), [BFF README](../../src/Bff/CareBridge.Bff/README.md#demo-sign-in)).

![Coordinator daily work: Cora's loop through the SPA; the contexts' events feed her queues and inbox, and live pushes refresh the screens](../images/domain/coordinator-daily-work.png)

*Cora's daily work: [interactive diagram](../diagrams/domain/coordinator-daily-work.workflow.html) · [dark theme](../images/domain/coordinator-daily-work-dark.png)*

## External systems

| System | Locally (`aspire run`) | In the Azure templates | How CareBridge uses it |
|---|---|---|---|
| **Identity provider** | Keycloak, realm imported from [`infra/keycloak/carebridge-realm.json`](../../infra/keycloak/carebridge-realm.json) on every start, with the four personas | Microsoft Entra External ID, set up by [`infra/entra`](../../infra/entra/README.md) | The BFF signs users in (OpenID Connect, authorization code with PKCE) and gets one access token per context API; every context API validates them. [Identity and access](identity.md) |
| **E-mail** | Mailpit (SMTP and a web inbox) | Azure Communication Services Email, with the notifications API's managed identity | The notifications context e-mails alert notifications ([notifications README](../../src/Contexts/Notifications/README.md#channels)) |
| **Home devices** | The device simulator ([`tools/DeviceSimulator`](../../tools/DeviceSimulator/README.md)), an AppHost resource that waits for its Start button | Not deployed | Posts batches of synthetic readings straight to the monitoring API with a client-credentials token of its own (role `Observations.Ingest`), not through the BFF |
| **Telemetry backend** | The Aspire dashboard, over OTLP | Azure Monitor (Application Insights and Log Analytics), SLO and dead-letter alerts, a workbook | Every process exports logs, metrics and traces with OpenTelemetry ([observability](observability.md), [developer guide](../developer/observability.md)) |

PostgreSQL and Azure Service Bus are inside the system boundary: each context owns its database, and the bus carries the
contexts' integration events ([02 · Containers](02-containers.md)).

## What is not in the system

The v0.6 documents described capabilities that v2 does not have, and these are deliberately absent:

- **No EHR or HL7 v2 integration, and FHIR for intake and a read-only export.** A discharge is entered at intake by a
  coordinator, or posted as a FHIR R4 transaction Bundle to the care-management facade at `/fhir/r4` through the BFF,
  with the same signed-in session and permission ([ADR-022](../decisions/022-fhir-r4-facade-with-the-firely-sdk.md)),
  which opens the same case. A case's care plan, tasks and readings can be read back as R4 `CarePlan`, `Task` and
  `Observation` resources at the same base, under the REST reads' permissions. There is no machine client for either.
  Nothing is pulled
  from or written to a hospital system, and no FHIR resource is stored. [ADR-003](../decisions/003-azure-health-data-services-fhir.md)
  (Azure Health Data Services) records a v0.6 design that was never built and is superseded.
- **No patient-facing channel.** No patient portal, SMS or push to patients; notifications go to staff only.
- **No platform administrator persona.** Health, dead letters and traces are operator concerns in the Aspire
  dashboard and Azure Monitor ([ADR-018](../decisions/018-identity-oidc-bff.md)).
- **No Kubernetes cluster, Cosmos DB or Azure SQL.** v2 runs on Azure Container Apps, PostgreSQL and Service Bus
  ([ADR-015](../decisions/015-technology-stack-and-version-policy.md), [ADR-017](../decisions/017-azure-container-apps-hosting.md)).
  The AppHost also publishes a Helm chart, which CI installs only on a throwaway kind cluster
  ([Kubernetes](../deployment/kubernetes.md)).
  The v0.6 architecture is [archived](../archive/v0.6/README.md).
