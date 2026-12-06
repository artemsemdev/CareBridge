# CareBridge documentation

CareBridge is a post-discharge care coordination platform: it follows patients through the first 30 days after a
hospital discharge, from the discharge case and its care plan to home readings, alerts, coordinator tasks,
appointments, notifications and an audit trail. It is a portfolio-grade reference implementation on .NET 11, Aspire,
PostgreSQL, Wolverine over Azure Service Bus, a YARP BFF and a React SPA.

> **Synthetic data only.** CareBridge is not a clinical system, a medical device or an EHR. No real patient data is
> used anywhere ([ADR-010](decisions/010-synthetic-data-only.md)).

This documentation is published as a site at <https://artemsemdev.github.io/CareBridge/> and lives in the
[`docs/`](https://github.com/artemsemdev/CareBridge/tree/master/docs) folder of the repository, where each page can be
read on GitHub too. The [source code](https://github.com/artemsemdev/CareBridge) holds the rest.

![System context: four personas use CareBridge through the browser; CareBridge depends on an identity provider, an e-mail service, simulated home devices and a telemetry backend](images/architecture/system-context.png)

*[Interactive diagram](diagrams/architecture/system-context.architecture.html) · [all diagrams](diagrams/gallery.md)*

## Where to start

| If you want to | Read |
|---|---|
| Read the story of the rewrite | The [case study: v0.6 to v2](case-study.md): what was wrong, the decisions, how it was delivered, the before/after metrics |
| Understand the problem and the scope | [Domain overview](product/domain-overview.md), [positioning](positioning.md) |
| See how it is built | [Architecture](architecture/README.md): the C4 views 01–05 and the reference pages |
| Know why it is built this way | [Architecture decision records](decisions/README.md) |
| Explore the diagrams | [Diagram gallery](diagrams/gallery.md): interactive Archify diagrams of the architecture, runtime flows, lifecycles and databases |
| Review security | [Threat model](security/threat-model.md), [OWASP ASVS 5.0 Level 2 checklist](security/asvs-l2.md) |
| Operate it | [Runbooks](runbooks/README.md), [CI/CD pipeline](deployment/ci-cd.md), [Azure landing zone](deployment/azure.md) (a reference, not deployed), [Kubernetes](deployment/kubernetes.md) (a Helm chart, smoke-tested on kind) |
| Run it and change it | [Local development](developer/local-development.md), [solution structure](developer/solution-structure.md), [test strategy](testing/test-strategy.md) |
| See where it came from | The [v2 rewrite plan](v2/rewrite-plan.md) and the [v0.6 archive](archive/v0.6/README.md) (historical, not maintained) |

## Sections

- **Overview**: this page, the [case study](case-study.md), the [positioning](positioning.md) and the
  [v2 rewrite plan](v2/rewrite-plan.md).
- **Product**: the [domain](product/domain-overview.md), the [observation reference](domain/observation-reference.md)
  (LOINC codes, UCUM units, ranges and alert thresholds) and the [accessibility audit](accessibility.md).
- **Architecture**: [system context](architecture/01-system-context.md),
  [containers](architecture/02-containers.md), [components](architecture/03-components.md),
  [runtime sequences](architecture/04-runtime-sequences.md), [quality attributes](architecture/05-quality-attributes.md),
  the [service catalog](architecture/service-catalog.md), the [API and event contracts](architecture/api-and-event-contracts.md),
  [identity](architecture/identity.md), the [audit log](architecture/audit-log.md) and
  [observability](architecture/observability.md).
- **Decisions**: [ADR-001 to ADR-021](decisions/README.md); ADR-013 onwards describe v2.
- **Diagrams**: [how the diagrams are made](diagrams/README.md) and the [gallery](diagrams/gallery.md).
- **Security**: the [threat model](security/threat-model.md), the [ASVS checklist](security/asvs-l2.md) and the
  [secret scan report](security/secret-scan-2026-12.md).
- **Operations**: the [runbooks](runbooks/README.md) and game days, the [CI/CD pipeline](deployment/ci-cd.md),
  the [Azure landing zone](deployment/azure.md), the [Kubernetes chart](deployment/kubernetes.md) and the
  [container images](deployment/container-images.md).
- **Developer**: [local development](developer/local-development.md), conventions for
  [APIs](developer/api-conventions.md), [data access](developer/data-access.md) and
  [messaging](developer/messaging.md), [releasing](developer/releasing.md).
- **Testing**: the [test strategy](testing/test-strategy.md) and [how to write tests](testing/how-to-write-tests.md).
- **Archive (v0.6)**: the [documents of the v0.6 code](archive/v0.6/README.md) that the rewrite replaced.
