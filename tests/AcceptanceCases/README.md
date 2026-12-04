# Acceptance-case catalogs

Legacy behaviors ported **as data, not code** ([test strategy §9](../../docs/testing/test-strategy.md#9-legacy-test-migration)).
Each catalog is a JSON file that lists the cases of one legacy test class: inputs, expected outcome, and the
legacy test the case came from. v2 tests load a catalog and run every case against the new implementation, so a
rule that the legacy code enforced cannot be lost in the rewrite.

| Catalog | Cases | Legacy source | Executed against legacy | Consumed by |
|---|---|---|---|---|
| [`caregap/threshold-evaluator`](caregap/threshold-evaluator.json) | 19 (`TE-01`…`TE-19`), 1 superseded | `CareBridge.CareGapEngine.UnitTests/ThresholdEvaluatorTests.cs` (deleted at #76) | Until #76, all 19; the legacy engine is deleted | #70: `Monitoring.Domain.Tests` `ThresholdAcceptanceCasesTests` runs all 19 (TE-17 included), the only runner since #76 |
| [`audit/audit-event-mapper`](audit/audit-event-mapper.json) | 19 (`AM-01`…`AM-19`) | `CareBridge.AuditService.UnitTests/AuditEventMapperTests.cs` | Yes, all 19 (`given`/`then`) | #84: `Audit.Domain.Tests` `AuditEventMapperAcceptanceCasesTests` runs every case's `v2` block through `AuditEntry.FromEvent` |
| [`audit/in-memory-audit-store`](audit/in-memory-audit-store.json) | 18 (`AS-01`…`AS-18`), 2 superseded | `CareBridge.AuditService.UnitTests/InMemoryAuditStoreTests.cs` | No, data only | #84: `Audit.Integration.Tests` `AuditStoreAcceptanceCasesTests` runs all 18 as written on the append-only PostgreSQL store (AS-15 and AS-16 check the validation that replaced the clamp) |
| [`audit/audit-event-handler`](audit/audit-event-handler.json) | 7 (`AH-01`…`AH-07`) | `CareBridge.AuditService.UnitTests/AuditEventHandlerTests.cs` | No, data only | #84: `Audit.Integration.Tests` `AuditEventHandlerAcceptanceCasesTests` runs every case's `v2` block through the Service Bus emulator |
| [`task/alert-to-task-mapping`](task/alert-to-task-mapping.json) | 6 (`AT-01`…`AT-06`) | `CareBridge.TaskService.UnitTests/AlertToTaskMappingTests.cs` (deleted at #83) | No, data only; until #83 `CatalogIntegrityTests` matched one case per legacy test run | #77: `Coordination.Domain.Tests` `TaskAcceptanceCasesTests` runs every case through `CareTask.CreateFromAlert`, the only runner |
| [`task/task-state-transitions`](task/task-state-transitions.json) | 12 (`TT-01`…`TT-12`) | `CareBridge.TaskService.UnitTests/TaskStateTransitionTests.cs` (deleted at #83) | No, data only; until #83 `CatalogIntegrityTests` matched one case per legacy test run | #77: `Coordination.Domain.Tests` `TaskAcceptanceCasesTests` runs every case against `CareTask.TargetStatus` and the aggregate, the only runner |
| [`appointment/appointment-state-transitions`](appointment/appointment-state-transitions.json) | 11 (`AP-01`…`AP-11`) | `CareBridge.AppointmentService.UnitTests/AppointmentStateTransitionTests.cs` (deleted at #83) | No, data only; until #83 `CatalogIntegrityTests` matched one case per legacy test run | #78: `Coordination.Domain.Tests` `AppointmentAcceptanceCasesTests` runs every case against `Appointment.TargetStatus` and the aggregate, the only runner |

92 cases in total: the 19 threshold cases and the 44 audit cases (19 + 18 + 7) named in the test strategy, the 18
task cases (6 + 12) ported at #77, and the 11 appointment cases ported at #78.

## File format

Every catalog follows [`acceptance-catalog.schema.json`](acceptance-catalog.schema.json):

```jsonc
{
  "catalog": "caregap/threshold-evaluator",       // = path under tests/AcceptanceCases, without .json
  "title": "Observation threshold rules",
  "description": "How to read given/when/then in this catalog ...",
  "legacySource": "tests/unit/.../ThresholdEvaluatorTests.cs",
  "consumedBy": ["#70 ..."],
  "cases": [
    {
      "id": "TE-17",                               // stable; never reused or renumbered
      "legacyTest": "Weight_AlwaysReturnsNull_ChangeRuleDeferred",
      "description": "One sentence: the behavior.",
      "status": "superseded",                      // optional; default "active"
      "supersededReason": "Replaced by the weight trend rule in #70 ...",
      "notes": "Optional hints for the v2 implementer.",
      "examples": [ ... ]                          // or "given" / "when" / "then"
    }
  ]
}
```

- **`given` / `when` / `then`** (or **`examples`** for input → outcome tables) hold the case itself. Their shape
  is specific to each catalog and documented in the catalog's `description`, because a threshold rule and an
  audit query have little in common.
- **Values are synthetic** ([ADR-010](../../docs/decisions/010-synthetic-data-only.md)): IDs such as
  `00000000-0000-4000-8000-000000000101`, MRNs such as `SYN-000017`, names with a `Test-` family name, e-mail on
  `example.com`. Where a legacy test used a realistic name (`Jane Doe`, `dr-smith`, `nurse-jane`), the case uses a
  synthetic value and says so in `notes`.
- **`status: superseded`** marks a legacy behavior that v2 deliberately replaces. It still holds for the legacy
  code, so it runs against legacy, and v2 theories skip it (`includeSuperseded: false`, the default).
- **`notes`** record known v2 differences, for example that the actor comes from the token `sub` (ADR-018) or that
  audit payloads are PHI-minimized.

## Using a catalog in a test

`CareBridge.BuildingBlocks.Testing` loads catalogs and turns them into xUnit v3 theory data. Each case becomes its
own test named after its ID and legacy test, for example `Evaluate_MatchesCatalog(testCase: TE-03 BloodPressure_AboveHighThreshold_ReturnsHigh)`.

```csharp
public sealed class ThresholdCase : AcceptanceCase
{
    public IReadOnlyList<ThresholdExample> Examples { get; set; } = [];
}

public static TheoryData<CatalogCase<ThresholdCase>> Cases =>
    AcceptanceCaseCatalog.TheoryData<ThresholdCase>("caregap/threshold-evaluator");

[Theory]
[MemberData(nameof(Cases))]
public void Evaluate_MatchesCatalog(CatalogCase<ThresholdCase> testCase)
{
    var outcomes = testCase.Case.Examples.Select(e => Evaluate(e.ObservationType, e.Value));
    ...
}
```

The loader finds this folder by walking up from the test binaries to `CareBridge.slnx`. Set
`CAREBRIDGE_ACCEPTANCE_CASES` to point it elsewhere.

## Keeping the catalogs honest

[`tests/AcceptanceCases.Tests`](../AcceptanceCases.Tests) checks the catalogs on every `dotnet test`:

- `CatalogIntegrityTests`: every catalog loads, has the expected case count, unique IDs, a superseded reason where
  needed, and a `legacyTest` that still exists in `legacySource`. Once a cutover deletes the `legacySource`, that last
  check is skipped and says so: the catalog stands alone.
- `AuditEventMapperCatalogTests`: runs all 19 mapper cases against the legacy `AuditEventMapper`.

The legacy-bound tests are deleted with the legacy code at the cutovers (#76 for CareGapEngine, #89 for
AuditService). The catalogs stay: from then on the v2 domain tests (#70, #84) are what run them. The task and
appointment catalogs had no legacy-bound runner; their legacy trace ended at #83.

### The threshold catalog after the monitoring cutover (#76)

The JSON file is the single source of the 19 threshold cases, and one test runs it:

- **Runs the cases:** `Monitoring.Domain.Tests` `ThresholdAcceptanceCasesTests` (#70) evaluates every case through the
  embedded rule catalog (`Monitoring.Domain.Rules`), with the legacy types mapped to their LOINC codes (blood pressure
  to systolic 8480-6, SpO2 to 59408-5, and so on). It includes the superseded TE-17, because a single weight still
  raises nothing in v2; the weight trend that replaces legacy's deferral has its own tests (`TrendRuleTests`,
  `TrendRuleProperties`).
- **Checks the file:** `CatalogIntegrityTests` keeps checking the case count (19), the IDs and the superseded reason.
  Its legacy trace (`Load_Catalog_PortsEveryLegacyTestExactlyOnce`) is skipped for this catalog, because
  `legacySource` (`ThresholdEvaluatorTests.cs`) was deleted with the engine. The field stays as the record of where
  each case came from; `legacyTest` names the legacy test of each case.
- **Deleted:** `ThresholdEvaluatorCatalogTests`, which ran the cases against the legacy `ThresholdEvaluator`, and the
  project's reference to `CareBridge.CareGapEngine`. `tests/AcceptanceCases.Tests` now references only the
  `AuditService`, until #89.

A change to a threshold rule that breaks a case fails `ThresholdAcceptanceCasesTests`. To change what a case expects,
edit the JSON (and say why in `notes`, or mark the case `superseded`); never renumber or reuse an ID.

### The task and appointment catalogs after the coordination cutover (#83)

The three JSON files are the single source of their 29 cases (6 + 12 + 11). They never had a legacy runner: the
legacy tests were checked only against the catalogs' `legacyTest` names.

- **Run the cases:** `Coordination.Domain.Tests` `TaskAcceptanceCasesTests` (#77) runs the 18 task cases and
  `AppointmentAcceptanceCasesTests` (#78) the 11 appointment cases, as before the cutover.
- **Check the files:** `CatalogIntegrityTests` keeps checking the case counts (6, 12, 11), the IDs and the superseded
  reasons. Its legacy trace (`Load_Catalog_PortsEveryLegacyTestExactlyOnce`) is skipped for these three catalogs,
  because their `legacySource` files (`AlertToTaskMappingTests.cs`, `TaskStateTransitionTests.cs`,
  `AppointmentStateTransitionTests.cs`) were deleted with the services. As for the threshold catalog, the field stays
  as the record of where each case came from.
- **Deleted:** nothing in `tests/AcceptanceCases.Tests`, which never referenced the Task or Appointment Service.

That makes four expected skips of the legacy trace (the threshold catalog and these three); the audit catalogs still
trace back to `CareBridge.AuditService.UnitTests` until #89.

### The audit catalogs and the v2 audit context (#84)

The legacy audit service still runs until #89, so the audit catalogs keep their legacy `given`/`when`/`then`, and two
of them carry the case restated for v2 in a `v2` block (`acceptance-catalog.schema.json`), whose shape each catalog's
`description` documents:

- **`audit/audit-event-mapper`**: the legacy cases keep running against the legacy `AuditEventMapper`
  (`AuditEventMapperCatalogTests`); `Audit.Domain.Tests` `AuditEventMapperAcceptanceCasesTests` runs each `v2` block
  (the v2 event types, PHI-minimized payloads, no action or actor role) through `AuditEntry.FromEvent`. AM-19 has one
  event of each of the 21 v2 event types.
- **`audit/in-memory-audit-store`**: no `v2` block. `Audit.Integration.Tests` `AuditStoreAcceptanceCasesTests` reads
  the legacy cases as written and runs each on a database of its own, through the consumer's appender and the list
  endpoint's query, as the append-only login; the catalog's `description` says how a legacy record maps to an audited
  v2 event. AS-15 and AS-16 are superseded (v2 rejects a page size outside 1 to 100 instead of clamping it), and the
  runner checks the rejection. AS-17 and AS-18 also check that concurrent appends leave one intact hash chain.
- **`audit/audit-event-handler`**: `Audit.Integration.Tests` `AuditEventHandlerAcceptanceCasesTests` puts each `v2`
  block's events on their topics in the Service Bus emulator (AH-02 twice with the same message id, AH-03 one of each
  type) and checks the records the running API stores and serves.

At #89 the legacy runner and `legacySource` files go; the v2 runners stay.

## Cut-over legacy tests

Legacy tests deleted at a cutover, and the v2 tests that cover their rules since then (with or without a catalog):

| Cutover | Legacy test | Covered by |
|---|---|---|
| #68 care-management | `CaseDbContextTests.CanAddAndRetrieveCase` | `CareManagement.Api.Tests`: `OpenCaseTests`, `GetCaseTests` |
| #68 care-management | `CaseDbContextTests.CanListCases` | `CareManagement.Api.Tests`: `ListCasesTests` |
| #68 care-management | `CaseDbContextTests.CanUpdateCaseStatus` | `CareManagement.Api.Tests`: `TransitionCaseTests`; `CareManagement.Domain.Tests`: `CaseTests`, `CaseLifecyclePolicyTests` (an invalid transition is now a 409, legacy finding F11) |
| #68 care-management | none: the Care Plan Service had no tests (plan activation, milestone completion from task and appointment events) | `CareManagement.Domain.Tests`: `CarePlanTests`, `MilestoneTests`, `TemplateInstantiationTests`; `CareManagement.Api.Tests`: `GetCarePlanTests`, `CompleteMilestoneTests`, `SkipMilestoneTests`, `MilestoneSchedulerTests`, `CoordinationCompletionTests` |

| #76 monitoring | `ThresholdEvaluatorTests` (19 tests in `CareBridge.CareGapEngine.UnitTests`) | The [`caregap/threshold-evaluator`](caregap/threshold-evaluator.json) catalog, run by `Monitoring.Domain.Tests`: `ThresholdAcceptanceCasesTests`; the rules themselves: `ThresholdRuleTests`, `TrendRuleTests`, `ThresholdRuleProperties`, `TrendRuleProperties`; through the API: `RuleEvaluationTests`, `AlertRaisingTests` |
| #76 monitoring | none: the Observation Service had no tests (recording with an `Idempotency-Key`, listing a case's readings) | `Monitoring.Domain.Tests`: `ObservationTests`, `MeasurementTests`, `ObservationTypeTests`; `Monitoring.Api.Tests`: `RecordObservationTests`, `RecordObservationBatchTests`, `ListCaseObservationsTests`, `GetObservationTests` |
| #76 monitoring | none: the care-gap engine's alert API had no tests (list, acknowledge, resolve, 409 for an invalid transition) | `Monitoring.Domain.Tests`: `AlertLifecycleTests`, `AlertDeduplicationTests`, `ResolutionNoteTests`; `Monitoring.Api.Tests`: `AlertQueryTests`, `AlertTriageTests` |
| #83 coordination | `AlertToTaskMappingTests` (6 test runs in `CareBridge.TaskService.UnitTests`) | The [`task/alert-to-task-mapping`](task/alert-to-task-mapping.json) catalog, run by `Coordination.Domain.Tests`: `TaskAcceptanceCasesTests`; the mapping itself: `CareTaskCreationTests`, `PolicyTests`, `CareTaskProperties`; through the API and the broker: `Coordination.Api.Tests` `AlertRaisedConsumerTests`, `Coordination.Integration.Tests` `AlertRaisedConsumerTests` |
| #83 coordination | `TaskStateTransitionTests` (12 test runs in `CareBridge.TaskService.UnitTests`) | The [`task/task-state-transitions`](task/task-state-transitions.json) catalog, run by `Coordination.Domain.Tests`: `TaskAcceptanceCasesTests`; the lifecycle itself: `CareTaskLifecycleTests`, `AssignmentTests`, `CareTaskProperties`; through the API: `TaskCommandTests` (an invalid transition is a 409) |
| #83 coordination | `AppointmentStateTransitionTests` (11 test runs in `CareBridge.AppointmentService.UnitTests`) | The [`appointment/appointment-state-transitions`](appointment/appointment-state-transitions.json) catalog, run by `Coordination.Domain.Tests`: `AppointmentAcceptanceCasesTests`; the lifecycle itself: `AppointmentLifecycleTests`, `AppointmentProposalTests`, `MissedDetectionTests`, `AppointmentProperties`; through the API: `AppointmentCommandTests`, `MissedAppointmentDetectionTests` |
| #83 coordination | none: the Task and Appointment services' APIs had no tests (create, list, update) | `Coordination.Api.Tests`: `CreateTaskTests`, `TaskQueryTests`, `CreateAppointmentTests`, `AppointmentQueryTests`; `Coordination.Integration.Tests`: `TaskEventsTests`, `AppointmentEventsTests` |
| #83 notifications | none: the Notification Service had no tests (e-mail and in-app records for raised alerts, booked and missed appointments and completed milestones; listing them) | `Notifications.Domain.Tests`: `NotificationTests`, `NotificationContentAndScheduleTests`, `RoutingPolicyTests`, `RoutingProperties`; `Notifications.Api.Tests`: `AlertConsumerTests`, `EmailDeliveryTests`, `InboxTests`, `EmailChannelTests`, `NotificationTemplatesTests`; `Notifications.Integration.Tests`: `AlertNotificationTests` |

No catalog targeted the case or care plan services, so none was removed or retargeted at #68. At #76 the threshold
catalog lost its legacy runner and kept its v2 one (see above); no catalog was removed or retargeted. At #83 the task
and appointment catalogs lost their legacy trace and kept their v2 runners (see above); no catalog was removed or
retargeted.

## Adding a catalog

1. Create `tests/AcceptanceCases/<area>/<name>.json` with `"catalog": "<area>/<name>"` and the `$schema` line.
2. Describe the `given` / `when` / `then` shape in `description`.
3. Add the catalog and its expected case count to `CatalogIntegrityTests` and to the table above.
