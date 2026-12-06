# 02 · Containers

**Document type:** Architecture: C4 level 2
**Status:** Living document, checked against the code of v2.0.0
**Last updated:** 2026-12-05

The deployable and runnable pieces of CareBridge, what each is responsible for, and how they talk. Every container
below is a resource in the Aspire AppHost,
[`src/AppHost/CareBridge.AppHost/AppHost.cs`](../../src/AppHost/CareBridge.AppHost/AppHost.cs), which is the single
source of truth for the topology locally and, through `aspire publish`, in Azure. What is inside a context is in
[03 · Components](03-components.md).

![Containers: the browser talks only to the BFF; the BFF proxies to six context APIs; the contexts own one database each on a shared PostgreSQL server and exchange integration events through Azure Service Bus](../images/architecture/containers.png)

*[Interactive diagram](../diagrams/architecture/containers.architecture.html) · [dark theme](../images/architecture/containers-dark.png)*

---

## Containers

| Container | Technology | Responsibility | Code |
|---|---|---|---|
| **SPA** | React 19, TypeScript, TanStack Router and Query, Tailwind CSS 4, Vite 8, the SignalR client | The user interface of all four personas. Reads through React Query, writes through mutations that invalidate the affected queries, and refetches when a live push says something changed. Holds no token. | [`src/Frontend`](../../src/Frontend/README.md) |
| **BFF** | ASP.NET Core on .NET 11, YARP 2.3, SignalR, EF Core 11 | The only process the browser talks to: OpenID Connect sign-in with a server-side session (cookie `__Host-carebridge-session`), CSRF header check, security headers and rate limits, `/api/{context}/...` proxied to the context APIs with a token per audience, a circuit breaker per context, the SPA's files, the live hub `/bff/hubs/live`, and access auditing of case reads; in a local demo run, the one-click persona sign-in (`/bff/demo/...`). Owns no business data. | [`src/Bff/CareBridge.Bff`](../../src/Bff/CareBridge.Bff/README.md) |
| **care-management API** | ASP.NET Core Minimal APIs, EF Core 11 (Npgsql), Wolverine 6.67 | Cases, care plans and milestones; the milestone scheduler | [`src/Contexts/CareManagement`](../../src/Contexts/CareManagement/README.md) |
| **monitoring API** | the same | Observations, the rules, alerts and their escalation | [`src/Contexts/Monitoring`](../../src/Contexts/Monitoring/README.md) |
| **coordination API** | the same | Tasks and appointments, missed-appointment detection | [`src/Contexts/Coordination`](../../src/Contexts/Coordination/README.md) |
| **notifications API** | the same, plus Scriban templates, SMTP and the Azure Communication Services e-mail client | Routing, the in-app inbox, e-mail delivery with retries | [`src/Contexts/Notifications`](../../src/Contexts/Notifications/README.md) |
| **audit API** | the same | The append-only, hash-chained audit log; verification and export | [`src/Contexts/Audit`](../../src/Contexts/Audit/README.md) |
| **insights API** | the same | The event archive and the read models of the dashboard and the case timeline | [`src/Contexts/Insights`](../../src/Contexts/Insights/README.md) |
| **Migrators** (`<context>-migrator`, `bff-migrator`) | .NET worker, EF Core migrations, Wolverine's message-store migration | Bring a database to the current schema, create Wolverine's tables, seed the demo data, then exit; the API starts only after its migrator succeeded (`WaitForCompletion`) | `src/Contexts/<Context>/<Context>.Migrator`, `src/Bff/CareBridge.Bff.Migrator` |
| **PostgreSQL 18** | One server (`postgres`); a `postgres:18` container locally | Seven databases, one per context and one for the BFF; each context database also holds Wolverine's outbox, inbox, schedule and dead letters | [`CareBridgeHostingExtensions.cs`](../../src/AppHost/CareBridge.Hosting/CareBridgeHostingExtensions.cs) |
| **Azure Service Bus** (`messaging`) | The Service Bus emulator locally (with its own SQL Server, Azure SQL Edge on arm64) | 21 topics, one per event type and version, and one subscription per consumer on each | [`CareBridgeMessagingHostingExtensions.cs`](../../src/AppHost/CareBridge.Hosting/CareBridgeMessagingHostingExtensions.cs) |
| **Keycloak** (run mode only) | Keycloak container, realm imported on every start | The local identity provider | [`CareBridgeIdentityHostingExtensions.cs`](../../src/AppHost/CareBridge.Hosting/CareBridgeIdentityHostingExtensions.cs) |
| **Mailpit** (run mode only) | Mailpit container | Local SMTP server and web inbox for the notifications e-mails | `AppHost.cs` |
| **Device simulator** (run mode only) | .NET worker | Synthetic live readings for the demo caseload | [`tools/DeviceSimulator`](../../tools/DeviceSimulator/README.md) |
| **Aspire dashboard** | Part of the AppHost locally; a Container Apps environment component in Azure | Logs, metrics and traces of every process over OTLP | [`src/ServiceDefaults`](../../src/ServiceDefaults) |

Every .NET process calls `AddServiceDefaults()` ([`src/ServiceDefaults`](../../src/ServiceDefaults)): OpenTelemetry
logs, metrics and traces, the `/health/live` and `/health/ready` probes, service discovery and the standard HTTP
resilience handler. The context APIs share the building blocks in [`src/BuildingBlocks`](../../src/BuildingBlocks/README.md)
(API conventions, data access, messaging, security, observability and the event contract base types).

## How they talk

| From → to | Protocol | Rules |
|---|---|---|
| Browser → BFF | HTTPS on one origin (`https://localhost:7100` locally) | Session cookie (`HttpOnly`, `Secure`, `SameSite=Strict`) and `X-CSRF: 1` on every `/api`, `/fhir` and `/bff` request. The browser never sees a token. |
| BFF → identity provider | OpenID Connect | Authorization code with PKCE; a token per context audience by token exchange (RFC 8693) with Keycloak, by the refresh token per API scope with Entra External ID. In a local demo run the BFF can also post a persona's Keycloak login form itself (`POST /bff/demo/sign-in`, off by default and refused outside `Development` or with Entra) |
| BFF → context API | HTTP, YARP | `/api/{context}/{**rest}` to the context's `/api/{rest}` with `Authorization: Bearer` for the audience `carebridge-{context}`; timeout and circuit breaker per context; the FHIR R4 facade's paths, `/fhir/r4/...`, unchanged to the context that serves each ([ADR-022](../decisions/022-fhir-r4-facade-with-the-firely-sdk.md)). **The only synchronous path into a context** ([ADR-014](../decisions/014-right-sized-service-decomposition.md), rule 3). |
| Device simulator → monitoring API | HTTP | `POST /api/v1/observations:batch` with its own client-credentials token (role `Observations.Ingest`), which monitoring trusts besides the BFF |
| Context → context | Integration events on Service Bus | Published through the producer's transactional outbox, received through the consumer's durable inbox. No context calls another, reads another's database or references another's projects except its `*.Contracts` ([ADR-014](../decisions/014-right-sized-service-decomposition.md), [ADR-016](../decisions/016-messaging-wolverine-outbox.md); `tests/Architecture.Tests`). |
| Service Bus → BFF | Subscription `bff` on the alert, task and notification topics | Plain `ServiceBusProcessor`s, no inbox; each event becomes a PHI-free SignalR push ([ADR-020](../decisions/020-live-updates-signalr-in-the-bff.md)) |
| BFF → Service Bus | Topic `carebridge.audit.patient-record-accessed.v1` | One event per user and case per 5 minutes when a case-scoped read succeeds; from an in-memory queue, no outbox ([audit log §7](audit-log.md)) |
| Notifications API → e-mail | SMTP (Mailpit) or Azure Communication Services | From the durable local queue `email-delivery`, with retries |
| Every process → telemetry | OTLP; the Azure Monitor exporter in Azure | W3C trace context flows through HTTP and through the messages' `parent-id` |

Which context publishes and subscribes to which topic is generated from the contracts and the AppHost in the
[event catalog](api-and-event-contracts.md#event-catalog): audit and insights subscribe to every context event;
coordination to `alert-raised`; notifications to `alert-raised`, `alert-escalated` and `appointment-missed`; monitoring
to `milestone-missed`; care-management to `task-completed` and `appointment-completed`.

**The emulator's connection budget.** The Service Bus emulator accepts at most 10 AMQP connections. Each context holds
exactly one (Wolverine's client, which its dead-letter monitor reuses), and the BFF one (its live feed and its access
events share a client): seven in all.

## Start-up order

`aspire run` starts the containers first, then for each context its migrator, and the API only after the migrator has
completed (`AddCareBridgeContext` in
[`CareBridgeHostingExtensions.cs`](../../src/AppHost/CareBridge.Hosting/CareBridgeHostingExtensions.cs)). A migrator
that fails leaves its API stopped. The BFF waits for its own migrator, Keycloak, Service Bus and the context APIs it
routes to ([`CareBridgeBffHostingExtensions.cs`](../../src/AppHost/CareBridge.Hosting/CareBridgeBffHostingExtensions.cs)). Topics and subscriptions are
declared in the AppHost and rendered into the emulator's configuration; the services never create broker entities and
need only the Data Sender and Data Receiver roles ([messaging §5](../developer/messaging.md#5-topology)).

The connection pools on the shared PostgreSQL server are capped per process
([`CareBridgePostgresConnectionBudget.cs`](../../src/AppHost/CareBridge.Hosting/CareBridgePostgresConnectionBudget.cs),
[quality attributes](05-quality-attributes.md#measured)).

---

## Deployment in the Azure templates

![Azure deployment: one Container Apps environment with the BFF as the only external ingress, the six context APIs with internal ingress, the migrators as jobs; PostgreSQL Flexible Server, Service Bus, Key Vault and Azure Monitor around it](../images/architecture/azure-deployment.png)

*[Interactive diagram](../diagrams/architecture/azure-deployment.architecture.html) · [dark theme](../images/architecture/azure-deployment-dark.png)*

`aspire publish` renders the same AppHost model into the Bicep committed in [`infra/azure`](../../infra/azure)
(`AzureLandingZoneExtensions.cs`); CI regenerates it and fails on drift (`scripts/ci/verify-azure-infra.sh`). **This
project never deploys it** ([Azure landing zone](../deployment/azure.md#a-reference-not-a-deployment)): the templates are
compiled, linted and scanned offline, and the deploy workflow stays inert.

| Locally (`aspire run`) | In the Azure templates (`aspire publish`) |
|---|---|
| Processes started by the AppHost | One container app per API and for the BFF, in one Container Apps environment (Consumption); the BFF is the only external ingress and keeps one replica (its SignalR hub is self-hosted); the context APIs have internal ingress and scale to zero |
| Migrators run before their API | Migrators are manually triggered Container Apps jobs that the deploy workflow runs before the apps get new revisions |
| `postgres:18` container | Azure Database for PostgreSQL Flexible Server, Burstable B2s, PostgreSQL 18, Microsoft Entra authentication only; each app connects with its managed identity |
| Service Bus emulator | Service Bus namespace (Standard), local authentication disabled; Data Sender and Data Receiver per app |
| Keycloak | Microsoft Entra External ID ([`infra/entra`](../../infra/entra/README.md)) |
| Mailpit | Azure Communication Services Email |
| No secrets store | Key Vault: the BFF's client secret (a Key Vault reference) and the key that wraps its Data Protection key ring |
| Aspire dashboard | Application Insights on a Log Analytics workspace, SLO burn-rate and dead-letter alerts, an availability test and a workbook ([observability](observability.md)) |
| — | A budget and optional Logic Apps that stop PostgreSQL outside demo hours ([cost guardrails](../deployment/azure.md#cost-guardrails-97)) |

Container images are built for every pull request and pushed to GHCR from `master`
([container images](../deployment/container-images.md)); the deploy workflow is described in
[CI/CD](../deployment/ci-cd.md#deploy-workflow).
