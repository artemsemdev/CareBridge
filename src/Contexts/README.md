# src/Contexts

The v2 bounded contexts live here, one folder per context ([ADR-014](../../docs/decisions/014-right-sized-service-decomposition.md)):

```text
src/Contexts/<Context>/
├── <Context>.Domain/      Pure domain model: aggregates, state machines, rules. No infrastructure.
├── <Context>.Api/         Host: vertical-slice features (Features/<Feature>/), the DbContext and its migrations,
│                          messaging and telemetry (Infrastructure/).
├── <Context>.Contracts/   Integration events. The only project other contexts may reference.
├── <Context>.Migrator/    Applies the migrations, creates the message store and seeds; runs before the Api.
└── README.md              How to wire the context into the AppHost.
```

| Context | Status |
|---|---|
| [CareManagement](CareManagement/README.md) | M3, built domain-first: `CareManagement.Domain` ([#61](https://github.com/artemsemdev/CareBridge/issues/61), [#62](https://github.com/artemsemdev/CareBridge/issues/62)), then the case intake and query API and the migrator ([#63](https://github.com/artemsemdev/CareBridge/issues/63)), the care plan and milestone API with the milestone scheduler ([#64](https://github.com/artemsemdev/CareBridge/issues/64)), in the AppHost behind the BFF, and its integration events with the consumers of coordination's events ([#65](https://github.com/artemsemdev/CareBridge/issues/65)). |
| [Monitoring](Monitoring/README.md) | M4, scaffolded from the context template: observation ingestion with the coded observation catalog, `Monitoring.Contracts` with `ObservationRecorded`, the migrator with a synthetic demo week, in the AppHost behind the BFF ([#69](https://github.com/artemsemdev/CareBridge/issues/69)). Then the rules engine ([#70](https://github.com/artemsemdev/CareBridge/issues/70)), the alert lifecycle ([#72](https://github.com/artemsemdev/CareBridge/issues/72)) and missed-milestone alerts from care-management's `milestone-missed` ([#71](https://github.com/artemsemdev/CareBridge/issues/71)). |
| [Coordination](Coordination/README.md) | M5, built contracts-first: `Coordination.Contracts` with `TaskCompleted` and `AppointmentCompleted`, which care-management consumes ([#65](https://github.com/artemsemdev/CareBridge/issues/65)). Then the task domain and API: tasks from monitoring's alerts and from coordinators, SLA due dates, assignment, the task events and the migrator, in the AppHost behind the BFF ([#77](https://github.com/artemsemdev/CareBridge/issues/77)); appointments follow in [#78](https://github.com/artemsemdev/CareBridge/issues/78). |
| [Notifications](Notifications/README.md) | M5, scaffolded from the context template: routing rules from configuration, PHI-guarded Scriban templates, the in-app inbox API and e-mail (Mailpit locally, Azure Communication Services in Azure) for monitoring's `alert-raised` and `alert-escalated`, `Notifications.Contracts` with `NotificationSent`, in the AppHost behind the BFF ([#80](https://github.com/artemsemdev/CareBridge/issues/80)). Real-time push ([#81](https://github.com/artemsemdev/CareBridge/issues/81)) and the notification center ([#82](https://github.com/artemsemdev/CareBridge/issues/82)) follow. |
| [Audit](Audit/README.md) | M6, scaffolded from the context template: the tamper-evident audit log of every integration event (the `audit` subscription of every topic, idempotent by event id) and of the case reads the BFF reports ([#85](https://github.com/artemsemdev/CareBridge/issues/85)), append-only at the database level (the API's login can only read and insert), linked by a SHA-256 hash chain with a verification endpoint, a filtered and paged query API and a CSV export of a case, in the AppHost behind the BFF ([#84](https://github.com/artemsemdev/CareBridge/issues/84), [docs/architecture/audit-log.md](../../docs/architecture/audit-log.md)). It publishes no events; its contract holds the BFF's access event. |
| [Insights](Insights/README.md) | M6, scaffolded from the context template: the read side. It consumes every integration event into an append-only event archive and PostgreSQL projections (dashboard, case timeline, alerts per day, task SLA, workload), rebuilds them from the archive in shadow tables with an atomic swap, and serves the dashboard, timeline and chart API, in the AppHost behind the BFF ([#86](https://github.com/artemsemdev/CareBridge/issues/86)). The dashboard and timeline UI follow ([#87](https://github.com/artemsemdev/CareBridge/issues/87), [#88](https://github.com/artemsemdev/CareBridge/issues/88)). |

Scaffold a context from the repository root with the `carebridge-context` template
([templates/carebridge-context](../../templates/carebridge-context/README.md)):

```bash
dotnet new install ./templates/carebridge-context
dotnet new carebridge-context -n <Context> -o .
```

A context can also be built domain-first (start with the generated `<Context>.Domain` project and its
`<Context>.Domain.Tests`) or contracts-first (start with `<Context>.Contracts`, when another context consumes its events
before it exists). List it in `SolutionLayoutTests.ContextsUnderConstruction`, with the layer it started with, until it
has every layer ([solution structure, section 5](../../docs/developer/solution-structure.md#5-architecture-tests)).

The folder is named `Contexts`, not `Services`, because the legacy v0.6 code lives in `src/services/` and
macOS file systems are case-insensitive.

See [docs/developer/solution-structure.md](../../docs/developer/solution-structure.md) for the layout, the
dependency rules and the architecture tests that enforce them.
