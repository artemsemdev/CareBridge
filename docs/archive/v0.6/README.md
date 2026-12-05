# Archive: CareBridge v0.6

> **Archived, read-only.** These documents describe the v0.6 code, which the v2 rewrite deleted ([#89](https://github.com/artemsemdev/CareBridge/issues/89)), and its delivery process and plans. The code remains at the tag [`v0.6-legacy`](https://github.com/artemsemdev/CareBridge/releases/tag/v0.6-legacy). They are kept for history and for the v0.6 → v2 case study. They are **not** maintained and do not match the current code. The current architecture is in [docs/architecture](../../architecture/README.md).

Current planning lives in GitHub Issues: the pinned [v2 Rewrite Program (#10)](https://github.com/artemsemdev/CareBridge/issues/10), the [milestones](https://github.com/artemsemdev/CareBridge/milestones), and the root [ROADMAP.md](../../../ROADMAP.md).

| Folder | Contents |
|---|---|
| [delivery/](delivery/) | v0.6 delivery dashboard, 8-wave delivery plan, epic files (52 issues), scope-intake guide |
| [architecture/](architecture/) | The v0.6 architecture set, archived by [#106](https://github.com/artemsemdev/CareBridge/issues/106): [solution architecture](architecture/solution-architecture.md), [service catalog](architecture/service-catalog.md) (the nine services and the gateway), [data architecture](architecture/data-architecture.md) (Azure SQL, Cosmos DB, FHIR), [API and event contracts](architecture/api-and-event-contracts.md), [Azure architecture](architecture/azure-architecture.md) and [Kubernetes architecture](architecture/kubernetes-architecture.md) (AKS, Helm), and the v0.6 part of [observability](architecture/observability.md) (Grafana, Prometheus) |
| [product/](product/) | The v0.6 [PRD](product/prd.md) (its functional requirements FR-1 to FR-10 are still cited by number), [core workflows](product/core-workflows.md), [non-functional requirements](product/non-functional-requirements.md) and [user personas](product/user-personas.md) (v2 personas: [ADR-018 §4](../../decisions/018-identity-oidc-bff.md)) |
| [developer/](developer/) | The v0.6 [architecture overview for developers](developer/architecture-overview-for-developers.md) and [coding boundaries](developer/coding-boundaries.md) (v2: [solution structure](../../developer/solution-structure.md)) |
| [deployment/](deployment/) | The v0.6 [deployment strategy](deployment/deployment-strategy.md) and [environments](deployment/environments.md) (AKS, Helm; v2: [Azure landing zone](../../deployment/azure.md)) |
