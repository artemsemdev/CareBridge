# CareBridge

[![CI](https://github.com/artemsemdev/CareBridge/actions/workflows/ci.yml/badge.svg?branch=master)](https://github.com/artemsemdev/CareBridge/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/artemsemdev/CareBridge?include_prereleases&display_name=tag)](https://github.com/artemsemdev/CareBridge/releases)
[![CodeQL](https://github.com/artemsemdev/CareBridge/actions/workflows/codeql.yml/badge.svg?branch=master)](https://github.com/artemsemdev/CareBridge/actions/workflows/codeql.yml)
[![Mutation score](https://img.shields.io/badge/mutation%20score%20%28domain%29-83%25-brightgreen)](https://github.com/artemsemdev/CareBridge/actions/workflows/mutation.yml)
[![OpenSSF Scorecard](https://api.scorecard.dev/projects/github.com/artemsemdev/CareBridge/badge)](https://scorecard.dev/viewer/?uri=github.com/artemsemdev/CareBridge)

Cloud-native post-discharge care coordination platform built as a portfolio-grade reference implementation for Azure and Kubernetes.

> Synthetic data only. CareBridge is not a production-certified clinical system, medical device, or EHR. No real patient data is used anywhere in this repository.

> **v2 rewrite in progress.** The v0.6 codebase described below is archived at tag [`v0.6-legacy`](https://github.com/artemsemdev/CareBridge/releases/tag/v0.6-legacy). CareBridge is being rewritten incrementally on .NET 11, Aspire and Azure Container Apps. Follow the [v2 Rewrite Program](https://github.com/artemsemdev/CareBridge/issues/10) and the [rewrite plan](docs/v2/rewrite-plan.md).

## What This Project Does

- Ingests synthetic discharge cases and creates active coordination workflows
- Activates care plans and tracks milestone completion
- Accepts remote observations and raises care-gap alerts
- Converts alerts into coordinator tasks, appointments, and notifications
- Exposes an operational dashboard, per-case timeline, and immutable audit trail
- Demonstrates local-first microservices patterns that map cleanly to Azure and AKS

## Why It Exists

Most healthcare portfolio projects are either too shallow to be technically credible or too broad to be believable. CareBridge focuses on one operational workflow, the first 30 days after hospital discharge, and uses it to demonstrate event-driven architecture, CQRS read models, observability, resilience, and healthcare-aware system design in a bounded, defensible scope.

## Current Status

`v0.6 Hardened` completed on `2026-04-02`.

| Area | Status |
|---|---|
| Delivery progress | 44 of 52 planned issues completed |
| Epic completion | 6 of 7 epics complete |
| Quality | 140 automated tests passing, solution builds with 0 warnings, frontend TypeScript compiles cleanly |
| What works today | Intake, care plans, monitoring, alerts, tasks, appointments, notifications, dashboard, timeline, audit, and service hardening |
| Next | Dockerfiles, Helm charts, Terraform, GitHub Actions CI/CD, and synthetic data generation tooling |

Progress is tracked in GitHub Issues: see [ROADMAP.md](ROADMAP.md) and the [v2 Rewrite Program](https://github.com/artemsemdev/CareBridge/issues/10). The v0.6 delivery documents are archived in [docs/archive/v0.6](docs/archive/v0.6/).

## Quickstart

Prerequisites: `.NET 11 SDK` (pinned in `global.json`), the [Aspire CLI](https://aspire.dev) 17, `Docker Desktop`, `Node.js` LTS, `gitleaks` and `lefthook`. Or skip the installs and open the repository in **GitHub Codespaces** or a local **dev container** (`.devcontainer/`), which has everything preinstalled.

```bash
curl -sSL https://aspire.dev/install.sh | bash   # install the Aspire CLI (once)
lefthook install                                 # git hooks: secrets, format, lint, commit messages (once per clone)
aspire run                                       # from the repository root
```

`aspire run` starts the whole stack with one command: PostgreSQL, the Service Bus emulator, Keycloak and Mailpit, the BFF, the v2 SPA, the care-management context (cases and care plans), the monitoring context (observations, care-gap rules and alerts), the coordination context (care tasks and appointments), the notifications context (in-app inbox and e-mail), the audit context (the tamper-evident audit log) and the insights context (dashboard and timeline projections). The legacy v0.6 services, gateway, shared libraries and SPA were deleted context by context at the cutovers ([#68](https://github.com/artemsemdev/CareBridge/issues/68), [#76](https://github.com/artemsemdev/CareBridge/issues/76), [#83](https://github.com/artemsemdev/CareBridge/issues/83), [#89](https://github.com/artemsemdev/CareBridge/issues/89)); the tag [`v0.6-legacy`](https://github.com/artemsemdev/CareBridge/releases/tag/v0.6-legacy) keeps them. Open the dashboard URL it prints to see every resource, its health, logs and traces. Credentials are generated Aspire parameters; no `.env` file is needed.

**Demo data.** The stack starts with the eight seeded demo cases. For the full synthetic demo, run the `demo-reset`
resource's **Reset demo data** command in the dashboard, or start with `aspire run -- --AppHost:GenerateDemoData=true`.
It resets every context and populates 60 synthetic cases with 30 days of readings, alerts, tasks and appointments
through the real APIs, including three story scenarios. Run it again at any time to reset the demo. See
[Demo data](docs/developer/demo-data.md) and [tools/SyntheticData](tools/SyntheticData/README.md).

Prerequisites per OS (macOS, Windows with WSL2, Linux), ports, parameters, the Apple Silicon note, test commands, the dev container, git hooks and troubleshooting: [Local Development Guide](docs/developer/local-development.md).

## Architecture At a Glance

[![CareBridge v2 in 3 minutes: the guided story of the containers diagram](docs/images/delivery/containers-story-poster.png)](docs/diagrams/README.md#story-video)

A 3-minute guided walkthrough of the v2 containers: a coordinator's request through the BFF, an abnormal reading
becoming an alert, every context reacting on its own subscription, and the live push to the browser
([story](docs/diagrams/architecture/containers.architecture.story.html), 1080p video on the v2.0.0 release).

Architecture details: [Architecture](docs/architecture/README.md) (C4: [system context](docs/architecture/01-system-context.md), [containers](docs/architecture/02-containers.md), [components](docs/architecture/03-components.md), [runtime sequences](docs/architecture/04-runtime-sequences.md), [quality attributes](docs/architecture/05-quality-attributes.md)), [Service Catalog](docs/architecture/service-catalog.md), and [API and Event Contracts](docs/architecture/api-and-event-contracts.md).

## Technology Stack

| Layer | Technology |
|---|---|
| Backend | .NET 11, ASP.NET Core Minimal APIs, EF Core |
| Frontend | React, TypeScript, Tailwind CSS, React Router, React Query |
| Local runtime | Aspire 17 AppHost (`aspire run`): PostgreSQL 18, Service Bus emulator, Keycloak, Mailpit |
| Target cloud | Azure Container Apps, PostgreSQL Flexible Server, Service Bus, Key Vault, Azure Monitor ([ADR-017](docs/decisions/017-azure-container-apps-hosting.md)). Provided as a reference and not deployed by this project: the Bicep generated by the AppHost in `infra/azure`, the deploy workflow and the scripts, all verified locally and in CI ([how](docs/deployment/azure.md#how-it-is-verified-locally)) |

## Documentation Map

[![Docs site](https://github.com/artemsemdev/CareBridge/actions/workflows/docs-site.yml/badge.svg?branch=master)](https://github.com/artemsemdev/CareBridge/actions/workflows/docs-site.yml) Read the documentation as a site, with search and the interactive diagrams: **<https://artemsemdev.github.io/CareBridge/>**

| Need | Document |
|---|---|
| Product intent and scope | [Domain Overview](docs/product/domain-overview.md), [System Context](docs/architecture/01-system-context.md), [Observation Reference](docs/domain/observation-reference.md) (LOINC codes, UCUM units, ranges and alert thresholds); v0.6 (historical): [PRD](docs/archive/v0.6/product/prd.md), [Core Workflows](docs/archive/v0.6/product/core-workflows.md) |
| Architecture | [Architecture (C4 01–05)](docs/architecture/README.md), [Service Catalog](docs/architecture/service-catalog.md), [API and Event Contracts](docs/architecture/api-and-event-contracts.md), [Security and Compliance](docs/architecture/security-and-compliance.md), [Observability](docs/architecture/observability.md), [Quality Attributes](docs/architecture/05-quality-attributes.md) (performance budgets, SLOs) |
| Security | [Threat Model (STRIDE)](docs/security/threat-model.md), [OWASP ASVS 5.0 Level 2 Checklist](docs/security/asvs-l2.md), the authenticated [ZAP baseline scan](docs/security/threat-model.md#7-zap-baseline-scan), [Security Policy](SECURITY.md) |
| Accessibility | [WCAG 2.2 AA audit of the SPA](docs/accessibility.md): scope, method, results per criterion and screen, the manual screen-reader checklist and the conformance statement |
| Delivery status | [ROADMAP.md](ROADMAP.md), [CHANGELOG.md](CHANGELOG.md), [Releases](https://github.com/artemsemdev/CareBridge/releases), [Rewrite plan](docs/v2/rewrite-plan.md), [v2 Rewrite Program](https://github.com/artemsemdev/CareBridge/issues/10), [v0.6 archive](docs/archive/v0.6/) |
| Developer onboarding | [Local Development Guide](docs/developer/local-development.md), [Demo data](docs/developer/demo-data.md), [Releasing](docs/developer/releasing.md), [Solution Structure](docs/developer/solution-structure.md), [Components](docs/architecture/03-components.md), [API Conventions](docs/developer/api-conventions.md), [Messaging](docs/developer/messaging.md) |
| Deployment design | [Azure Landing Zone](docs/deployment/azure.md) (a reference; this project is not deployed to Azure), [CI/CD Pipeline](docs/deployment/ci-cd.md); v0.6 (historical): [Deployment Strategy](docs/archive/v0.6/deployment/deployment-strategy.md), [Environment Strategy](docs/archive/v0.6/deployment/environments.md) |
| Decisions and operations | [ADRs](docs/decisions/), [Runbooks](docs/runbooks/) |

## Roadmap

- `v0.7 Cloud-Deployed`: multi-stage Dockerfiles, Helm charts, Terraform, and GitHub Actions pipelines
- `v1.0 Demo-Ready`: synthetic data generator and a guided end-to-end walkthrough

The v2 roadmap supersedes the v0.6 milestones above. See [ROADMAP.md](ROADMAP.md).

## Project Standards

- [Contributing Guide](CONTRIBUTING.md)
- [Security Policy](SECURITY.md), [Threat Model](docs/security/threat-model.md) and [ASVS 5.0 Level 2 Checklist](docs/security/asvs-l2.md)
- [License](LICENSE)
