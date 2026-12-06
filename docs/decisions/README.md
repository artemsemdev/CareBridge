# Architecture Decision Records

Decisions are recorded as ADRs: Context, Decision, Consequences, Alternatives Considered. ADRs are immutable once accepted. A changed decision gets a new ADR that supersedes the old one, and the old one is marked `Superseded by ADR-NNN`.

ADR-001 to ADR-012 describe the v0.6 architecture (tag `v0.6-legacy`). ADR-013 onwards describe the v2 rewrite (see the [rewrite plan](../v2/rewrite-plan.md)).

| ADR | Title | Status |
|---|---|---|
| [001](001-microservices-architecture.md) | Microservices Architecture | Superseded by ADR-014 |
| [002](002-azure-kubernetes-service.md) | Azure Kubernetes Service for Container Orchestration | Superseded by ADR-017 |
| [003](003-azure-health-data-services-fhir.md) | Azure Health Data Services FHIR for Clinical Interoperability | Superseded by ADR-022 |
| [004](004-azure-service-bus.md) | Azure Service Bus for Asynchronous Domain Event Messaging | Superseded by ADR-016 |
| [005](005-azure-sql-for-transactional-data.md) | Azure SQL for Transactional Service Databases | Superseded by ADR-015 |
| [006](006-read-models-cosmos-db.md) | Cosmos DB for Read Models and Audit Store | Superseded by ADR-015 |
| [007](007-workload-identity.md) | AKS Workload Identity for Pod-to-Azure Authentication | Superseded by ADR-017 |
| [008](008-opentelemetry-azure-monitor.md) | OpenTelemetry with Azure Monitor for Observability | Accepted (v0.6) |
| [009](009-react-bff-frontend.md) | React TypeScript SPA with ASP.NET Core BFF | Superseded by ADR-015, ADR-018 |
| [010](010-synthetic-data-only.md) | Synthetic Data Only -- No Real PHI Support | Accepted |
| [011](011-playwright-e2e-testing.md) | Playwright for End-to-End Testing | Superseded by ADR-019 |
| [012](012-hardening-observability-patterns.md) | Hardening and Observability Patterns | Accepted (v0.6) |
| [013](013-strangler-fig-rewrite.md) | Incremental Strangler-Fig Rewrite on Trunk | Accepted |
| [014](014-right-sized-service-decomposition.md) | Right-Size the Service Decomposition | Accepted |
| [015](015-technology-stack-and-version-policy.md) | Technology Stack and Version Support Policy | Accepted |
| [016](016-messaging-wolverine-outbox.md) | Messaging with Wolverine, Transactional Outbox/Inbox over Azure Service Bus | Accepted |
| [017](017-azure-container-apps-hosting.md) | Azure Container Apps Hosting | Accepted |
| [018](018-identity-oidc-bff.md) | Identity: OIDC BFF, Keycloak Locally, Entra External ID in Azure, Zero-Trust Services | Accepted |
| [019](019-test-strategy-and-quality-gates.md) | Test Strategy and Quality Gates | Accepted |
| [020](020-live-updates-signalr-in-the-bff.md) | Live Updates with SignalR Self-Hosted in the BFF, Fed by a Non-Durable Service Bus Subscription | Accepted |
| [021](021-documentation-site-zensical.md) | Documentation Site with Zensical on GitHub Pages | Accepted |
| [022](022-fhir-r4-facade-with-the-firely-sdk.md) | FHIR R4 Facade with the Firely SDK | Accepted |

## Adding an ADR

1. Copy the structure of the latest ADR and use the next free number: `NNN-short-slug.md`.
2. Open a PR that links the issue it resolves; add a row to this table, and the page to the `nav` of
   [`zensical.toml`](../../zensical.toml) (the [documentation site](../deployment/ci-cd.md#documentation-site) does not
   build with a page missing from it).
3. If it replaces a decision, set the old ADR's status to `Superseded by ADR-NNN` in the same PR.
