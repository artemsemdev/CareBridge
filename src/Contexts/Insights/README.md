# Insights

The insights bounded context ([ADR-014](../../../docs/decisions/014-right-sized-service-decomposition.md)): the read
side of CareBridge ([#86](https://github.com/artemsemdev/CareBridge/issues/86)). It consumes every integration event the
other contexts publish, keeps each one in an append-only event archive, and projects it, in the same transaction, into
read models in PostgreSQL: the dashboard's key figures, the case timeline, alerts per day, task SLA compliance and the
workload per coordinator. A rebuild replays the archive into shadow tables and swaps them in atomically. Insights reads
no other context's database and calls no other service (architecture rule 9): everything it knows came as an event.
The dashboard UI ([#87](https://github.com/artemsemdev/CareBridge/issues/87)) and the timeline tab
([#88](https://github.com/artemsemdev/CareBridge/issues/88)) are built on its API. The context was scaffolded from the
`carebridge-context` template ([templates/carebridge-context](../../../templates/carebridge-context/README.md)).

| Project | What it holds | Status |
|---------|---------------|--------|
| `Insights.Domain` | The consumed facts as a C# union (`CareEvent`), the projector, the per-entity states with their merges (`Join`), the timeline entries, and the read models: the executable definition of every number the API serves. No infrastructure. | Done (#86) |
| `Insights.Api` | The host: the consumer (`InsightsEventsHandler`, `EventProjector`), the event archive, the projection tables, the rebuilder and its checksum, the query API, `InsightsDbContext` and its migrations, messaging and telemetry. | Done (#86) |
| `Insights.Contracts` | No event: insights publishes nothing. Holds the name of its subscription, `InsightsSubscription.Name`. The only project other contexts may reference. | Done (#86) |
| `Insights.Migrator` | Applies the migrations, creates Wolverine's message store, and rebuilds the projections from the archive when needed (see [Rebuild](#event-archive-and-rebuild)). No seed. Runs before the API. | Done (#86) |

## Projections

Every consumed event is mapped to the domain (`ContractMapper`: enums by name, instants in UTC at microsecond
precision, PostgreSQL's) and projected into these tables:

| Table | Key | What it holds |
|---|---|---|
| `case_timeline` | event id | One PHI-free entry per event of a case: its category (`case`, `carePlan`, `observation`, `alert`, `task`, `appointment`, `notification`), short type, instant, a summary of codes, statuses and dates, the severity of an alert, and the ids of the care plan, milestone, observation, alert, task, appointment or notification it is about. A notification without a case has no entry. |
| `case_state` | case | Status (last writer wins on the change instant), discharge date, opened and readmitted instants. |
| `alert_state` | alert | Case, type, severity, raised, acknowledged, escalated and resolved instants. |
| `task_state` | task | Case, type, priority, status, due time, assignee (the latest assignment), completion and whether it was on time. |
| `milestone_state` | milestone | Case, care plan, code, due date, status (planned, completed, skipped, missed). |
| `appointment_state` | appointment | Case, type, schedule, status, missed instant. |
| `alert_stats_daily` | (UTC day, severity) | Alerts raised, acknowledged, escalated and resolved that day: the alerts-per-day chart. An alert counts as raised on the day of the reading that raised it (`alert-raised`'s `effectiveAt`, or `raisedAt` when that is earlier or absent), so late readings, such as the demo's back-dated history, land on their own days (#306). The other counts use their event's instant. |

The dashboard, the workload and the SLA compliance are queries over these tables, not stored rows: they depend on the
time they are asked at, so storing them would make them stale the moment they were written.

**Overdue is decided at query time.** A task is overdue when it is open (Open, InProgress or Deferred) and its due time
is before `asOf`, the instant of the request; no scheduler and no "task-overdue" event exists. The same holds for
"upcoming appointments" (booked in the next 7 days) and for the 30-day windows of the readmission risk proxy. Every
response that depends on the time says which `asOf` it used.

**Out of order and duplicates.** The outbox of each context orders nothing across topics, and the broker delivers at
least once. So every state is a merge of facts with join semantics (`Join`: commutative, associative, idempotent): the
earliest opening, the latest status by its own change instant (the later enum member at the same instant), the first
time an alert was acknowledged, and so on. A task-completed that arrives before its task-created gives a completed task
that the creation fills in later; a missed milestone completed late is completed. Timeline rows are keyed by event id.
`alert_stats_daily` is the one additive projection, so it must see each event once: the archive guarantees that (below).
CsCheck properties check that any order of any history, with duplicates, gives the same projections and the same read
models as the history in order.

## Event archive and rebuild

**The archive.** `event_archive` holds every consumed event once: its event id (the CloudEvents id, which is the Service
Bus message id and Wolverine's envelope id), type, version, occurred-at instant, case and payload (`jsonb`, as
published), plus an archive position (an identity column) and the archive instant. It is append-only: nothing updates or
deletes a row.

**The live path**, in one transaction (Wolverine's EF Core transaction, `EventProjector`):

1. Take the projection gate shared (`pg_advisory_xact_lock_shared`): many events project concurrently.
2. `INSERT ... ON CONFLICT (event_id) DO NOTHING` into the archive. If the row was already there (a redelivery, a
   duplicate publish), stop: nothing else changes, and the additive counters are not counted twice.
3. Project the event and merge the changed rows into the tables (`ProjectionWriter`). First lock each state row the
   event changes, in key order (`ProjectionRowLocks`: `pg_advisory_xact_lock(table, row)`, which also covers a row not
   created yet): a second event about the same row waits for the first to commit, then merges into its row. Events
   about one entity arrive together on different topics (intake publishes `case-opened` and `case-status-changed` in
   one transaction), and before #318 both inserted the new row: the loser failed on the primary key (`pk_case_state`)
   and was retried. Should a write still fail on the row version (`xmin`) or a primary key, Wolverine retries it (20,
   50, 100, 250, 500 ms). The one row many events share, a day's `alert_stats_daily` count, is written last and
   atomically instead: `INSERT ... ON CONFLICT (day, severity) DO UPDATE SET raised = raised + excluded.raised, ...`. A
   concurrent writer waits for the row lock until the commit instead of failing, so a burst of alerts loses no race and
   needs no retry (#280: read, added to and written back under `xmin`, it ran out of retries under the k6 load and
   dead-lettered alerts).
4. Commit with Wolverine's inbox row. A payload insights cannot read (an unknown enum member, an empty id, a code
   longer than the column) is non-transient and dead-lettered at once.

**The rebuild** (`ProjectionRebuilder`, run by the migrator):

1. **Replay** the archive in one REPEATABLE READ snapshot, in (occurred-at, event id) order, into the in-memory
   projection state, with the merges the live path uses.
2. **Shadow:** create the projection tables in the schema `insights_rebuild`, from the same EF Core model as the live
   ones, and bulk-insert the replayed rows. The live consumer goes on projecting into `public` meanwhile.
3. **Swap**, one transaction: take the gate exclusive, which waits for the events being projected and holds back new
   ones; project the tail into the shadow tables (the archive rows the snapshot did not see: positions after the last it
   saw, and the gaps below it that transactions still open at the snapshot left); `ALTER TABLE ... SET SCHEMA` the live
   tables to `insights_retired` and the shadow tables to `public`; drop both schemas; log the run in
   `projection_rebuilds` with the number of replayed and tail events and the checksums before and after.

**No live event is lost.** An event committed before the snapshot is replayed; one committed after it is in the tail;
one that arrives during the swap waits on the gate (it takes the gate before it archives) and projects into the new
tables after the commit. `RebuildTests.EventsProjectedDuringARebuild_AreInTheRebuiltProjections` projects events
between the replay and the swap and while the swap starts, and compares the result with a database that projected all
of them live.

**When it runs.** The migrator rebuilds when it is started with `--rebuild-projections`
(`Insights:Projections:Rebuild=true`), when the last logged rebuild has another `ProjectionVersion` than the code, or
when no rebuild was logged yet (a fresh database gets an empty one that records the version). Bump
`ProjectionVersion.Current` with any change to what a projection holds for the same events; the next deployment's
migration job then rebuilds before the new API starts. To rebuild by hand against a local database:

```bash
env "ConnectionStrings__insights-db=Host=localhost;Database=insights;Username=postgres;Password=PLACEHOLDER" \
  dotnet run --project src/Contexts/Insights/Insights.Migrator -- --rebuild-projections
```

**Checksum.** `ProjectionChecksum` hashes every projection table (each row as `to_jsonb` without the audit columns, in
key order, `COLLATE "C"`, in UTC) and the per-table hashes together. A rebuild of projections that the live path built
has the same checksum before and after (`RebuildTests`), whatever order the events arrived in.

The replay holds the projections in memory: sized for the demo's and a pilot's volumes, not for years of events. The
archive has no retention: it is the source of every rebuild.

## API

`Insights.Api` serves `/api/v1/insights/...`; through the BFF the SPA calls it as `/api/insights/v1/insights/...`
(ADR-018). Every endpoint needs a token for the audience `carebridge-insights` and the permission `insights.read`
(ADR-018 §4, `AuthorizationMatrixTests`): Cora (CareCoordinator), Dr. Lee (Clinician) and Omar (OpsManager) hold it;
Ava (Auditor) does not and gets `403`. Insights is eventually consistent: an event counts once insights has consumed it.

| Endpoint | What it returns |
|---|---|
| `GET /api/v1/insights/dashboard` | The key figures as of now (`asOf`): active cases (Open, Active, OnHold); open alerts in total, by severity and escalated; open, overdue and unassigned tasks; missed milestones; booked appointments in the next 7 days; the 30-day readmission risk proxy (below). |
| `GET /api/v1/insights/cases/{caseId}/timeline` | A case's timeline, newest first, the event id breaking ties, in cursor pages (`cursor`, `pageSize` 1 to 100, default 25). `category` can be repeated and matches any of its values. A case insights has no events for has an empty timeline. A cursor from another case or a malformed one is a `400` on `cursor`. |
| `GET /api/v1/insights/alert-stats?from&to` | For each UTC day of the range and each severity: alerts raised, acknowledged, escalated and resolved that day, zeros included. |
| `GET /api/v1/insights/task-sla?from&to` | Tasks completed per UTC day, on time (completed at or before the due time) or late, the totals and the compliance rate (`null` when nothing was completed). |
| `GET /api/v1/insights/workload` | Open and overdue tasks per assignee as of now: the busiest first, the unassigned work (`assigneeUserId: null`) last. User ids only: the SPA resolves names. |

`from` and `to` are dates (`yyyy-MM-dd`, UTC days, both included), default the last 30 days; `from` after `to` or a
range over 366 days is a `400` on the parameter.

**Readmission risk proxy** (`ReadmissionRiskProxy`), a proxy, not a prediction: `casesInWindow` are the active cases
discharged in the last 30 days; `atRiskCases` those of them with an open High or Critical alert, a missed milestone or an
appointment missed in the last 30 days; `readmittedCases` the cases readmitted in the last 30 days within 30 days of
their discharge.

```json
{
  "asOf": "2026-12-04T09:30:00.000000+00:00",
  "activeCases": 7,
  "openAlerts": { "total": 4, "critical": 1, "high": 1, "medium": 2, "low": 0, "escalated": 1 },
  "tasks": { "open": 9, "overdue": 2, "unassigned": 3 },
  "missedMilestones": 1,
  "upcomingAppointments": 3,
  "readmissionRisk": { "windowDays": 30, "casesInWindow": 6, "atRiskCases": 2, "readmittedCases": 1 }
}
```

A timeline entry:

```json
{
  "eventId": "019a8f3e-5f10-7c22-8b11-2a4c6e8f0b14",
  "caseId": "0190d000-0000-7000-8000-000000900001",
  "category": "alert",
  "eventType": "alert-raised",
  "occurredAt": "2026-12-01T08:01:05.120318+00:00",
  "summary": "Critical threshold alert raised (rule threshold.oxygen-saturation)",
  "severity": "critical",
  "carePlanId": null, "milestoneId": null, "observationId": "019a8f3e-5e01-7b10-8a00-1f2e3d4c5b6a",
  "alertId": "019a8f3e-5f10-7c22-8b11-2a4c6e8f0b13", "taskId": null, "appointmentId": null, "notificationId": null
}
```

Errors are RFC 9457 problems. Every response has an example in the OpenAPI document; its snapshot
`contracts/openapi/insights.v1.json` is what the SPA's client is generated from (`src/Frontend`, `pnpm api:generate`).
After an API change:

```bash
CAREBRIDGE_EXPORT_OPENAPI=true dotnet test tests/Insights.Api.Tests --filter "FullyQualifiedName~OpenApiSnapshotTests"
```

## Integration events

Insights publishes nothing. It consumes, through its own subscription `insights` on each topic:

| Producer | Events (all version 1) |
|---|---|
| care-management | `case-opened`, `case-status-changed`, `care-plan-activated`, `milestone-completed`, `milestone-skipped`, `milestone-missed` |
| monitoring | `observation-recorded`, `alert-raised`, `alert-acknowledged`, `alert-resolved`, `alert-escalated` |
| coordination | `task-created`, `task-assigned`, `task-status-changed`, `task-completed`, `appointment-booked`, `appointment-status-changed`, `appointment-completed`, `appointment-missed` |
| notifications | `notification-sent` |

`ConsumedEvents.Types` lists them; `HostWiringTests` checks that the host subscribes to exactly these, and
`AppHostInsightsModelTests` that the AppHost gives every topic an `insights` subscription. A new event a context
publishes needs a union case in `CareEvent`, which every projection's `switch` must then handle before it compiles.

`CareBridge.Insights` meters: `carebridge.events.projected` and `carebridge.events.skipped` (duplicates), both by
`carebridge.event.category`. A case, an alert or a user is never a tag.

## Tests

```bash
dotnet test tests/Insights.Domain.Tests
dotnet test tests/Insights.Api.Tests            # Docker for the [IntegrationFact] tests
dotnet test tests/Insights.Integration.Tests    # Docker: PostgreSQL 18 and the Service Bus emulator
```

- **Unit and property tests** (`Insights.Domain.Tests`): the projector for every event, out-of-order and duplicate
  events per entity, the joins' laws, the read models (overdue at query time, the risk proxy's windows, the workload's
  order, SLA days); CsCheck properties: any order with duplicates gives the same projections, dashboard, workload and
  charts; alert-day counts add up to the alert events; summaries stay within their column.
- **API tests** (`Insights.Api.Tests`, PostgreSQL through `WebApplicationFactory`): every contract event consumed
  through Wolverine, archived in its wire format and on the timeline; the same event id delivered again or concurrently
  archived and counted once; out-of-order events give the same rows; non-transient refusals; every query against an
  oracle computed from the archive; validation problems; the model, the migrations and the shadow tables matching the
  live ones; the authorization matrix and its completeness; the OpenAPI snapshot.
- **Integration tests** (`Insights.Integration.Tests`): the migrator on an empty database and run twice; the rebuild
  with an identical checksum, the same checksum from another delivery order, lost projections restored, events projected
  during a rebuild kept, a version change rebuilding without being asked, alert counts once per event; restart
  persistence (a new host on the same database serves the same dashboard and timeline); real contract events on the
  Service Bus emulator, a redelivered message archived once, and the dashboard over the broker equal to the archive's;
  `ConcurrencyTests` (#280): 64 alert events of one day and severity projected at once with no retry lose no race and
  count exactly, racing copies and redeliveries count once, a count rolled back with its transaction counts once when
  redelivered, and the same burst over the broker dead-letters nothing; `StateRowRaceTests` (#318): the intake events of
  a case, and every event of a case history, projected at once with no retry lose no race on a state row and give the
  rows of a serial order.
- **AppHost** (`tests/CareBridge.AppHost.Tests`): `AppHostInsightsModelTests` (database, migrator, identity, the
  subscription on every topic, the BFF route, the Azure parameter and Bicep), and the smoke test reads the case timeline
  through the BFF once a completed task's event has reached insights.

### Legacy reporting tests

The legacy `CareBridge.ReportingService.UnitTests` (27 tests, deleted with the Reporting Service at #89) were not ported
as an acceptance catalog: they asserted counters that event handlers increment and decrement in an in-memory store, which v2 replaces with merged per-entity
states and read models computed at query time, so their given/when/then would not run against v2 without a translation
layer. Their rules are covered by plain tests instead:

| Legacy tests | Covered by |
|---|---|
| `DashboardEventHandlerTests`: `CaseCreated_IncrementsActiveCaseCount`, `CaseUpdated_ToClosed_DecrementsActiveCaseCount` | `InsightsReadModelsTests.ActiveCases_AreOpenActiveOrOnHold`, `ProjectorTests.CaseOpened_IsAnOpenCase_SinceItOpened` |
| `AlertRaised_IncrementsOpenCountAndSeverity`, `AlertAcknowledged_ShiftsFromOpenToAcknowledged` | `InsightsReadModelsTests.OpenAlerts_AreCountedBySeverity_UntilResolved` (an acknowledged alert stays open until resolved) |
| `TaskCreated_IncrementsOpenTaskCount`, `TaskCompleted_DecrementsOpenTaskCount` | `InsightsReadModelsTests.OverdueTasks_AreOpenTasksPastTheirDueTime_AtQueryTime`, `ProjectorTests.TaskMovedToCompleted_IsCompletedAtThatTime` |
| `AppointmentBookedAndCompleted_UpdatesPendingCount` | `InsightsReadModelsTests.MissedMilestones_AndUpcomingAppointments_AreCounted` |
| `DuplicateEvent_IsSkipped` (both handlers), `InMemoryReadModelStoreTests.EventDedup_*` | `ProjectionStateTests.SameEventId_IsAppliedOnce`, `EventConsumerTests.SameEventId_DeliveredAgain_IsArchivedOnce_AndCountedOnce`, `BrokerConsumptionTests.SameMessage_Redelivered_IsArchivedAndCountedOnce` |
| `CountsNeverGoBelowZero` | No counter is decremented any more; `ProjectionProperties.AnyOrder_WithDuplicates_*` |
| `TimelineEventHandlerTests`: `CaseCreated_AddsTimelineEntry`, `AllEventTypes_CreateCorrectEntries`, `AlertEntry_IncludesSeverity`, `TimelineEntry_HasHumanReadableDescriptions` | `ProjectorTests.EveryEvent_HasAPhiFreeTimelineEntry_InItsCategory`, `AlertEntries_CarryTheSeverity_AndTheAlert`, `EventConsumerTests.EveryConsumedEvent_IsArchivedInItsWireFormat_AndOnTheCaseTimeline` |
| `OutOfOrderEvents_AreSortedByTimestamp`, `InMemoryReadModelStoreTests.Timeline_ReturnedSortedByTimestampDescending`, `AddTimelineEntry_AppearsInTimeline` | `QueryTests.Timeline_PagesNewestFirst_FiltersByCategory_AndKeepsItsCursorToTheCase` |
| `InMemoryReadModelStoreTests.GetDashboardSummary_ReturnsDefaults_WhenEmpty`, `GetOrCreateTimeline_ReturnsEmptyTimeline_WhenCaseNotFound` | `InsightsReadModelsTests.EmptyProjections_GiveZeros`, `QueryTests.Timeline_OfACaseWithoutEvents_IsEmpty` |
| Superseded: `ActorField_PopulatedFromEvent` (v2 events carry no actor name, event contract policy §5), `RecentCases_CappedAt10` and `TopAlerts_SortedBySeverityThenAge` (the case and alert lists are care-management's and monitoring's APIs), `UpdateDashboardSummary_ModifiesState` and `GetDashboardSummary_ReturnsSnapshot_NotReference` (no mutable in-memory store) | — |

## Wire it into the AppHost

`src/AppHost/CareBridge.AppHost/AppHost.cs` adds `"insights"` to the subscriptions of every
`AddCareBridgeIntegrationEvent`, then:

```csharp
var insights = builder.AddCareBridgeContext(
        "insights",
        apiProjectPath: "../../Contexts/Insights/Insights.Api/Insights.Api.csproj",
        migratorProjectPath: "../../Contexts/Insights/Insights.Migrator/Insights.Migrator.csproj",
        postgres)
    .WithCareBridgeMessaging(messaging)
    .WithCareBridgeIdentity(identity);   // audience carebridge-insights; in Azure, parameter insights-api-client-id

bff.WithContextRoute(insights.Api);      // /api/insights/... through the BFF
```

The resources are `insights-db`, `insights-migrator` (run to completion before the API starts) and `insights`. In
Azure the API accepts tokens with its own app registration's client ID in `aud` (parameter `insights-api-client-id`,
`CAREBRIDGE_INSIGHTS_API_CLIENT_ID` for `scripts/azure/deploy.sh`). `infra/azure` has the context's Container App,
migration job, managed identities and role assignments, and its subscriptions in `messaging/messaging.bicep`;
`scripts/ci/verify-azure-infra.sh --update` regenerates it.

## Change the model

```bash
dotnet ef migrations add <Name> \
  --project src/Contexts/Insights/Insights.Api \
  --context InsightsDbContext \
  --output-dir Infrastructure/Persistence/Migrations
```

`--context` is needed because the shadow tables have a context of their own (`ShadowProjectionDbContext`).
`HostWiringTests.Migrations_MatchTheModel` fails until you add the migration, and
`ShadowTables_AreTheLiveTablesTwins_InTheRebuildSchema` if the shadow model drifts. Bump `ProjectionVersion.Current`
when the change alters what a projection holds, so the migrator rebuilds.
