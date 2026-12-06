# CareBridge

**Post-discharge care coordination for the first 30 days after a hospital stay.** A reference implementation of
six event-driven bounded contexts on .NET 11 and Aspire, a backend-for-frontend and a React SPA, with the tests,
security reviews and documentation a production system would need. Synthetic data only.

[![CI](https://github.com/artemsemdev/CareBridge/actions/workflows/ci.yml/badge.svg?branch=master)](https://github.com/artemsemdev/CareBridge/actions/workflows/ci.yml)
[![CodeQL](https://github.com/artemsemdev/CareBridge/actions/workflows/codeql.yml/badge.svg?branch=master)](https://github.com/artemsemdev/CareBridge/actions/workflows/codeql.yml)
[![OpenSSF Scorecard](https://api.scorecard.dev/projects/github.com/artemsemdev/CareBridge/badge)](https://scorecard.dev/viewer/?uri=github.com/artemsemdev/CareBridge)
[![Line coverage (domain)](https://img.shields.io/badge/line%20coverage%20%28domain%29-99%25-brightgreen)](docs/testing/test-strategy.md#42-coverage-and-mutation-targets)
[![Line coverage (SPA)](https://img.shields.io/badge/line%20coverage%20%28SPA%29-95%25-brightgreen)](docs/testing/test-strategy.md#42-coverage-and-mutation-targets)
[![Mutation score](https://img.shields.io/badge/mutation%20score%20%28domain%29-83%25-brightgreen)](https://github.com/artemsemdev/CareBridge/actions/workflows/mutation.yml)
[![Release](https://img.shields.io/github/v/release/artemsemdev/CareBridge?include_prereleases&display_name=tag)](https://github.com/artemsemdev/CareBridge/releases)
[![License: MIT](https://img.shields.io/github/license/artemsemdev/CareBridge)](LICENSE)

> **Synthetic data only.** CareBridge is a portfolio reference implementation, not a medical device, an EHR or a
> production-certified clinical system. No real patient data is used anywhere in this repository
> ([ADR-010](docs/decisions/010-synthetic-data-only.md)).

## Why

The weeks after discharge are when follow-up breaks down: a worrying home reading nobody sees, an outreach call that
never happens, a missed appointment. Coordination teams often track this across spreadsheets, inboxes and the EHR.
CareBridge puts that window into one event-driven workflow, so a risk becomes a task with an owner and a deadline, and
every step is traceable.

It is also a bounded answer to a portfolio problem: a domain deep enough to show real architecture trade-offs, and small
enough that every claim below links to the code, test or document that backs it.

## Features

A discharge opens a case, the case gets a care plan with time-boxed milestones, home readings are checked against rules,
and every rule hit or missed milestone becomes an alert, a task and a notification. Four synthetic personas
([ADR-018](docs/decisions/018-identity-oidc-bff.md)) see the parts their role allows:

| Persona | Role | What they do in CareBridge |
|---|---|---|
| **Cora** | Care coordinator | Takes patients in; follows each care plan and its milestones; works the alert queue and the task board; books appointments; gets in-app and e-mail notifications, updated live |
| **Dr. Lee** | Clinician | Triages alerts (acknowledge, resolve with a note); reads vital-sign trends per case; adjusts care plans |
| **Omar** | Operations manager | Watches open alerts, task SLAs and workload on the insights dashboard; assigns work; looks up who opened a case |
| **Ava** | Auditor | Reads the tamper-evident audit log, with no access to case data; checks the hash chain; exports a case's trail as CSV |

Behind the screens: LOINC/UCUM-validated observations, versioned rule definitions (thresholds and a weight-gain trend),
alert de-duplication and escalation, task SLAs by priority, missed-appointment detection, a per-case timeline, an
append-only audit log of every integration event and every case read, and a FHIR R4 facade: a discharge can arrive as a
FHIR Bundle, and care plans, tasks and readings can be read as FHIR resources.

## Demo

![One-click sign-in as Cora; a deteriorating heart-failure case and its vital-sign charts; its weight-gain alert acknowledged; the follow-up task started in the work queue](docs/images/screenshots/demo.gif)

One-click sign-in as Cora, a deteriorating heart-failure case (`PT-900001`), its weight-gain alert acknowledged and the
follow-up task started.

| | |
|---|---|
| ![The persona landing page with one-click sign-in for the four synthetic personas](docs/images/screenshots/persona-landing.png) | ![The insights dashboard: active cases, open alerts, overdue tasks, missed milestones, upcoming appointments and a readmission-risk proxy](docs/images/screenshots/insights-dashboard.png) |
| **Persona landing:** one click signs a persona in | **Insights dashboard** (Omar) |
| ![The alert queue filtered to reading and trend alerts: weight-gain alerts, open, acknowledged and resolved](docs/images/screenshots/alert-queue.png) | ![Case PT-900001's Observations tab: heart rate and systolic blood pressure charts against their alert thresholds, the case's open alerts and the form to record a reading](docs/images/screenshots/case-vitals.png) |
| **Alert queue** (Cora, Dr. Lee) | **Case detail with vital-sign charts** |
| ![The work queue board: open and in-progress follow-up tasks with priority, due time and assignee](docs/images/screenshots/work-queue.png) | ![The audit log as Ava: the hash chain verified across every record, and the latest records](docs/images/screenshots/audit-log.png) |
| **Work queue** (Cora) | **Audit log** (Ava) |

[![CareBridge v2 in 3 minutes: the guided story of the containers diagram](docs/images/delivery/containers-story-poster.png)](https://github.com/artemsemdev/CareBridge/releases/download/v2.0.0/carebridge-v2-story.mp4)

**Story video (3 minutes):** a guided walkthrough of the v2 containers: a coordinator's request through the BFF, an
abnormal reading becoming an alert, every context reacting on its own subscription, and the live push to the browser.
The 1080p MP4 is attached to the
[v2.0.0 release](https://github.com/artemsemdev/CareBridge/releases/download/v2.0.0/carebridge-v2-story.mp4); the
[interactive story](docs/diagrams/architecture/containers.architecture.story.html) plays in a browser
([how it is made](docs/diagrams/README.md#story-video)).

**No live hosted demo.** The Azure templates are a reference that is never deployed (see
[Current limitations](#current-limitations)); the demo runs on your machine. To read the documentation as a site, with
search and the interactive diagrams: **<https://artemsemdev.github.io/CareBridge/>**.

### Run the demo

1. `aspire run` from the repository root (prerequisites in [Getting started](#getting-started)).
2. Open <https://localhost:7100> and press **Sign in as Cora** (or Dr. Lee, Omar, Ava). No password: the BFF signs the
   persona in through Keycloak, and a short product tour starts. **Switch persona** is in the user menu.
3. For the full caseload, run **Reset demo data** on the `demo-reset` resource in the Aspire dashboard (or start with
   `aspire run -- --AppHost:GenerateDemoData=true`): 60 synthetic cases with 30 days of readings, alerts, tasks and
   appointments, written through the real APIs, including three story scenarios. Run it again at any time.

Details: [Running the demo](docs/developer/local-development.md#running-the-demo) and [Demo data](docs/developer/demo-data.md).

## Tech stack

| Layer | Technology |
|---|---|
| Backend | .NET 11, ASP.NET Core Minimal APIs (vertical slices), EF Core on PostgreSQL 18 with one database per context |
| Messaging | Wolverine with a transactional outbox and durable inbox over Azure Service Bus (the emulator locally) |
| Edge and identity | YARP backend-for-frontend with a cookie session; OpenID Connect with Keycloak locally and Microsoft Entra External ID in the Azure templates; SignalR live updates |
| Frontend | React 19, TypeScript, Vite 8, Tailwind CSS 4, TanStack Router and Query, typed clients generated from each context's OpenAPI document, Storybook |
| Local runtime | Aspire 17 AppHost: one `aspire run` for PostgreSQL, the Service Bus emulator, Keycloak, Mailpit, the BFF, the SPA and the six contexts |
| Interoperability | FHIR R4 with the Firely SDK: discharge intake as a `transaction` Bundle, read-only `CarePlan`, `Task` and `Observation` ([ADR-022](docs/decisions/022-fhir-r4-facade-with-the-firely-sdk.md)) |
| Observability | OpenTelemetry traces, metrics and logs in every process, W3C trace context across HTTP and messages; the Aspire dashboard locally, Azure Monitor in the templates |
| Tests | xUnit v3, CsCheck, Testcontainers, ArchUnitNET, Verify, Vitest, Playwright, axe-core, k6, Stryker.NET and StrykerJS |
| Target cloud (templates only) | Azure Container Apps, PostgreSQL Flexible Server, Service Bus, Key Vault, Azure Monitor: Bicep generated from the AppHost ([ADR-017](docs/decisions/017-azure-container-apps-hosting.md)) |

## Architecture

![CareBridge v2 containers: the SPA and the BFF, six bounded contexts with their own PostgreSQL databases, Azure Service Bus topics between them, Keycloak and Mailpit](docs/images/architecture/containers.png)

Six bounded contexts (care management, monitoring, coordination, notifications, audit, insights) each own their data and
talk only through integration events; the browser talks only to the BFF. Read on:

- [Architecture (C4)](docs/architecture/README.md): [system context](docs/architecture/01-system-context.md),
  [containers](docs/architecture/02-containers.md), [components](docs/architecture/03-components.md),
  [runtime sequences](docs/architecture/04-runtime-sequences.md), [quality attributes](docs/architecture/05-quality-attributes.md)
- [Diagram gallery](docs/diagrams/gallery.md): interactive Archify diagrams of the architecture, runtime flows,
  domain lifecycles, ERDs, the repository and the rewrite ([how they are made](docs/diagrams/README.md))
- [Architecture decision records](docs/decisions/README.md): 22 ADRs, including what was rejected and why

## Getting started

Prerequisites: the .NET 11 SDK (pinned in `global.json`), the [Aspire CLI](https://aspire.dev) 17, Docker Desktop,
Node.js LTS with pnpm, `gitleaks` and `lefthook`. Or open the repository in **GitHub Codespaces** or the **dev container**
(`.devcontainer/`), which has everything preinstalled.

```bash
curl -sSL https://aspire.dev/install.sh | bash   # install the Aspire CLI (once)
lefthook install                                 # git hooks: secrets, format, lint, commit messages (once per clone)
aspire run                                       # the whole stack, from the repository root
```

`aspire run` prints the Aspire dashboard URL, with every resource's health, logs and traces. Credentials are generated
Aspire parameters kept in the AppHost's user secrets; no `.env` file is needed. Then follow [Run the demo](#run-the-demo).

Common checks:

```bash
dotnet build CareBridge.slnx -c Release -warnaserror
scripts/ci/run-tests.sh unit|architecture|contract|integration|apphost
cd src/Frontend && pnpm install && pnpm test && pnpm lint
```

Per-OS prerequisites (macOS, Windows with WSL2, Linux), ports, parameters, the Apple Silicon note, every test command and
troubleshooting: [Local Development Guide](docs/developer/local-development.md).

## Engineering highlights

Each claim links to its evidence.

- **Transactional outbox and durable inbox.** A context's state change and the events it publishes commit in one
  PostgreSQL transaction; consumers de-duplicate through a durable inbox, retry, then dead-letter, with a replay tool and
  a runbook. Integration tests prove the outbox commits atomically and the inbox applies a message once.
  [ADR-016](docs/decisions/016-messaging-wolverine-outbox.md),
  [Messaging](docs/developer/messaging.md#6-storage-outbox-and-inbox),
  [dead-letter replay](docs/runbooks/dead-letter-replay.md)
- **Context isolation enforced by tests, not convention.** Contexts reference each other only through `*.Contracts`,
  make no HTTP or gRPC calls to each other, and keep their domain free of infrastructure; ArchUnitNET rules fail the build
  otherwise. [`tests/Architecture.Tests`](tests/Architecture.Tests/V2ArchitectureTests.cs),
  [dependency rules](docs/architecture/03-components.md#projects-and-dependency-rules)
- **No tokens in the browser.** The BFF runs the OIDC code flow with PKCE, holds the tokens server-side, gives the SPA a
  cookie session with a CSRF header, and exchanges a token per context audience. Tests assert that no token reaches the
  browser. [ADR-018](docs/decisions/018-identity-oidc-bff.md), [BFF](src/Bff/CareBridge.Bff/README.md#session),
  [`SessionTests`](tests/Bff.Tests/SessionTests.cs)
- **Tamper-evident audit log.** Every integration event and every case read is recorded in a log that is append-only at
  the database level (locally the audit login can only read and insert) and linked by a SHA-256 hash chain with a verification
  endpoint. [Audit log design](docs/architecture/audit-log.md)
- **18 kinds of tests, each with a tool and a gate.** From domain unit and property-based tests to Testcontainers
  integration, contract snapshots, an authorization matrix over every endpoint and persona, visual regression,
  Playwright journeys, resilience and chaos, and k6. Domain line coverage is 98.7 to 99.8 % per context (gate 80 %), the
  SPA's 95 % (gate 60 %, 70 % for features); the whole .NET solution is at 61 %. Two of the 18, post-deploy smoke and
  synthetic monitoring, exist for a deployment and so do not run here.
  [Test strategy](docs/testing/test-strategy.md#3-test-type-matrix)
- **Mutation score 83 %.** Stryker.NET killed 83.2 % of 1,924 mutants across the six domain projects (each gated at
  60 %). [Mutation testing](docs/testing/test-strategy.md#45-mutation-testing)
- **Performance budgets as k6 thresholds.** On one 4-vCPU GitHub-hosted runner that runs the whole stack and k6
  together: 200 observations/s sustained, ingestion acknowledgment p95 41 ms (budget 200 ms), dashboard p95 23 ms
  (300 ms), case list p95 13 ms (200 ms), abnormal reading to its alert p95 62 ms (30 s).
  [Measured](docs/architecture/05-quality-attributes.md#measured)
- **Threat model and OWASP ASVS 5.0 level 2.** A STRIDE model per element and trust boundary, and a self-assessment of
  every ASVS L2 requirement: of 191 applicable, 148 met, 32 partial with follow-ups, 11 risk-accepted. An authenticated
  ZAP baseline scan; CodeQL, dependency review, gitleaks and Trivy on every pull request.
  [Threat model](docs/security/threat-model.md), [ASVS L2](docs/security/asvs-l2.md)
- **WCAG 2.2 AA audit.** Every criterion that tools and scripted browsers can check passes in light and dark themes and
  is guarded in CI (axe on every story and screen, keyboard, reflow at 320 px, reduced motion, ARIA snapshots).
  [Accessibility audit](docs/accessibility.md)
- **Infrastructure generated, not hand-written.** The Azure Bicep is generated from the same AppHost that runs locally;
  a CI job regenerates it and fails on any drift, then runs `bicep build`, `bicep lint` and Trivy. The deploy scripts are
  tested against a fake Azure CLI. [Drift check](docs/deployment/azure.md#drift-check),
  [How it is verified](docs/deployment/azure.md#how-it-is-verified-locally). The same AppHost also publishes a Helm
  chart, checked for drift the same way and installed on a kind cluster in CI, where the `@smoke` tests run against it.
  [Kubernetes](docs/deployment/kubernetes.md)
- **FHIR R4 without a FHIR store.** A discharge Bundle goes through the same intake use case, permission and outbox
  events as the REST API; three contexts export their own data as R4 resources behind one FHIR base in the BFF, and the
  tests validate what the export writes against the R4 core definitions.
  [ADR-022](docs/decisions/022-fhir-r4-facade-with-the-firely-sdk.md), [sample Bundles](samples/fhir/README.md)
- **Signed supply chain.** 16 chiseled, non-root container images on GHCR, each with an SBOM and SLSA build provenance
  attestation that `gh attestation verify` checks. [Container images](docs/deployment/container-images.md#verifying-an-image)
- **A real rewrite, not a greenfield.** v2 replaced a 10-service .NET 9 system one bounded context at a time
  (strangler fig, [ADR-013](docs/decisions/013-strangler-fig-rewrite.md)), with a pre-release per milestone and the
  legacy code deleted at each cutover. [ROADMAP.md](ROADMAP.md), [rewrite plan](docs/v2/rewrite-plan.md)

## Current limitations

- **Not deployed, by design.** The Azure templates, the CD workflow and the scripts are a reference anyone can apply;
  this project never deploys them, so there is no hosted demo. They are verified locally and in CI, not against a real
  subscription, and the SLO alerts and workbook queries have not run against real telemetry. The Helm chart is installed
  only on a throwaway kind cluster in CI, not on AKS. [Azure](docs/deployment/azure.md#not-verified-against-real-azure),
  [Kubernetes](docs/deployment/kubernetes.md#what-is-verified-and-what-is-not)
- **WCAG 2.2 AA conformance is partial** until the manual screen-reader checklist is run.
  [Conformance statement](docs/accessibility.md#conformance-statement)
- **Security is self-assessed, not certified.** No active ZAP scan and no external penetration test.
- **Performance is measured on one machine under load from the same machine.** Cross-context latencies under load
  measure the local Service Bus emulator, which throttles its whole namespace at about 60 to 80 messages a second,
  sent plus received, while the k6 ingestion alone publishes 200 events a second
  ([measured in #287](docs/architecture/05-quality-attributes.md#the-service-bus-emulators-ceiling)). The emulator can also hang at start-up; the AppHost
  restarts it once ([#276](https://github.com/artemsemdev/CareBridge/issues/276)).
- **FHIR is a facade, not a FHIR server:** a discharge Bundle in, read and one search by case out, a curated ICD-10-CM
  value set, no SMART on FHIR scopes, and reachable only with a BFF session.
  [ADR-022](docs/decisions/022-fhir-r4-facade-with-the-firely-sdk.md#consequences)
- **Single replicas where it matters.** Live updates (SignalR) and the case-read audit buffer live in one BFF replica;
  a BFF crash can lose access-audit events, which are counted and logged.
  [Audit log, "Delivery, and its limits"](docs/architecture/audit-log.md#delivery-and-its-limits)
- **No user directory.** Tasks are assigned by user subject, and the workload chart shows shortened user ids.
- **Notifications cover alerts and missed appointments only;** none yet for appointment reminders, missed milestones or
  task assignments.
- **The demo sign-in lets anyone who reaches `localhost:7100` act as any persona.** It is on only in a local
  `Development` run with Keycloak, by design ([threat model R13](docs/security/threat-model.md#5-accepted-risks)).
- **Developer environment verified on macOS (Apple Silicon) and Linux;** Windows is untested.

Each release lists its known limitations in its notes ([template](.github/release-notes-template.md)).

## Roadmap

Done: M0 to **M9 · Stretch**. The rewrite was released as `v2.0.0` (M8), and FHIR R4 intake and export with the Helm
chart validated on kind as `v2.1.0` (M9). No work is planned; the future work the docs name (SMART on FHIR, an AKS
deployment) is listed under "Later". Out of scope: real patient data, multi-tenancy, certification. See
[ROADMAP.md](ROADMAP.md).

## Documentation map

[![Docs site](https://github.com/artemsemdev/CareBridge/actions/workflows/docs-site.yml/badge.svg?branch=master)](https://github.com/artemsemdev/CareBridge/actions/workflows/docs-site.yml) Read the documentation as a site, with search and the interactive diagrams: **<https://artemsemdev.github.io/CareBridge/>**

| Need | Document |
|---|---|
| Product intent and scope | [Domain Overview](docs/product/domain-overview.md), [System Context](docs/architecture/01-system-context.md), [Observation Reference](docs/domain/observation-reference.md) (LOINC codes, UCUM units, ranges and alert thresholds); v0.6 (historical): [PRD](docs/archive/v0.6/product/prd.md), [Core Workflows](docs/archive/v0.6/product/core-workflows.md) |
| Architecture | [Architecture (C4 01–05)](docs/architecture/README.md), [Diagrams](docs/diagrams/README.md), [Service Catalog](docs/architecture/service-catalog.md), [API and Event Contracts](docs/architecture/api-and-event-contracts.md) (REST, FHIR R4 and events; [FHIR samples](samples/fhir/README.md)), [Security and Compliance](docs/architecture/security-and-compliance.md), [Observability](docs/architecture/observability.md), [Quality Attributes](docs/architecture/05-quality-attributes.md) (performance budgets, SLOs) |
| Security | [Threat Model (STRIDE)](docs/security/threat-model.md), [OWASP ASVS 5.0 Level 2 Checklist](docs/security/asvs-l2.md), the authenticated [ZAP baseline scan](docs/security/threat-model.md#7-zap-baseline-scan), [Security Policy](SECURITY.md) |
| Accessibility | [WCAG 2.2 AA audit of the SPA](docs/accessibility.md): scope, method, results per criterion and screen, the manual screen-reader checklist and the conformance statement |
| Testing | [Test strategy](docs/testing/test-strategy.md) (the 18 test types, gates, coverage and mutation), [How to write tests](docs/testing/how-to-write-tests.md) |
| Case study | [v0.6 → v2](docs/case-study.md): the 23 findings, the ten v2 decisions, the strangler-fig delivery, before/after diagrams and metrics |
| Delivery status | [ROADMAP.md](ROADMAP.md), [CHANGELOG.md](CHANGELOG.md), [Releases](https://github.com/artemsemdev/CareBridge/releases), [Rewrite plan](docs/v2/rewrite-plan.md), [v2 Rewrite Program](https://github.com/artemsemdev/CareBridge/issues/10), [v0.6 archive](docs/archive/v0.6/) |
| Developer onboarding | [Local Development Guide](docs/developer/local-development.md), [Demo data](docs/developer/demo-data.md), [Releasing](docs/developer/releasing.md), [Solution Structure](docs/developer/solution-structure.md), [Components](docs/architecture/03-components.md), [API Conventions](docs/developer/api-conventions.md), [Messaging](docs/developer/messaging.md) |
| Deployment design | [Azure Landing Zone](docs/deployment/azure.md) (a reference; this project is not deployed to Azure), [Kubernetes](docs/deployment/kubernetes.md) (a Helm chart generated by the AppHost, smoke-tested on kind), [CI/CD Pipeline](docs/deployment/ci-cd.md), [Container Images](docs/deployment/container-images.md); v0.6 (historical): [Deployment Strategy](docs/archive/v0.6/deployment/deployment-strategy.md), [Environment Strategy](docs/archive/v0.6/deployment/environments.md) |
| Decisions and operations | [ADRs](docs/decisions/), [Runbooks](docs/runbooks/) |

## Contributing

Issues and pull requests are welcome. The [Contributing Guide](CONTRIBUTING.md) covers the workflow (Conventional
Commits, the required CI checks, how to reproduce each locally), the git hooks and the conventions for tests, contracts
and diagrams.

## Security

Report vulnerabilities privately as described in the [Security Policy](SECURITY.md). The
[threat model](docs/security/threat-model.md) and the [ASVS 5.0 level 2 checklist](docs/security/asvs-l2.md) describe
what is protected and how.

## License

[MIT](LICENSE).
