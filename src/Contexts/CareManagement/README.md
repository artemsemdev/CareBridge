# CareManagement

The care-management bounded context ([ADR-014](../../../docs/decisions/014-right-sized-service-decomposition.md)):
a patient's post-discharge case, its care plan and the plan's milestones. It replaced the v0.6 Case Service and Care
Plan Service, which were deleted at the cutover ([#68](https://github.com/artemsemdev/CareBridge/issues/68)): the BFF
routes cases and care plans only here, under `/api/care-management`. The context was scaffolded from the `carebridge-context` template
([templates/carebridge-context](../../../templates/carebridge-context/README.md)) and is built domain-first.

| Project | What it holds | Status |
|---------|---------------|--------|
| `CareManagement.Domain` | The domain model: the `Case` and `CarePlan` aggregates, their state machines, value objects, domain events and the cross-aggregate policy; the care plan templates as data, with diagnosis-driven selection. No infrastructure. | Done ([#61](https://github.com/artemsemdev/CareBridge/issues/61), [#62](https://github.com/artemsemdev/CareBridge/issues/62)) |
| `CareManagement.Api` | The host: vertical-slice features, the `DbContext` and its migrations, messaging and telemetry. | Done: intake and query API ([#63](https://github.com/artemsemdev/CareBridge/issues/63)), care plan and milestone API and the milestone scheduler ([#64](https://github.com/artemsemdev/CareBridge/issues/64)), FHIR R4 intake ([#114](https://github.com/artemsemdev/CareBridge/issues/114), see [FHIR R4 facade](#fhir-r4-facade)), FHIR CarePlan export ([#115](https://github.com/artemsemdev/CareBridge/issues/115)) |
| `CareManagement.Contracts` | The integration events other contexts consume (see [Integration events](#integration-events)). The only project they may reference. | Done ([#65](https://github.com/artemsemdev/CareBridge/issues/65)) |
| `CareManagement.Migrator` | Applies the migrations, creates Wolverine's message store and seeds the demo caseload. Runs before the API. | Done ([#63](https://github.com/artemsemdev/CareBridge/issues/63)) |

Tests: `tests/CareManagement.Domain.Tests` (unit, CsCheck property-based and Verify snapshot tests, ADR-019 layers 1
and 2), `tests/CareManagement.Api.Tests` (the API through `WebApplicationFactory` on PostgreSQL, the authorization
matrix and the OpenAPI contract, layers 3 and 6) and `tests/CareManagement.Integration.Tests` (the migrator and the
integration events against PostgreSQL and the Service Bus emulator, layers 4 and 5); see [Tests](#tests). With its
Contracts project in place the context has every layer, and every architecture rule runs against it
([solution structure, section 5](../../../docs/developer/solution-structure.md#5-architecture-tests)).

## Domain model

```text
CareManagement.Domain/
├── Common/      AggregateRoot, IDomainEvent, DomainError, Result<T> (a union), Transition<TStatus>, Reason
├── Cases/       Case, CaseStatus, CaseAction, CaseOutcome, PatientRef, DiagnosisCode, DischargeDate, case events
├── CarePlans/   CarePlan, Milestone, statuses, TemplateRef, MilestoneDefinition, MilestoneSource, plan events,
│                CompleteMilestoneResult (a union)
├── Policies/    CaseLifecyclePolicy: the rules that span a case and its plan
└── Templates/   Care plan templates as data (*.json, embedded), their JSON Schema, CarePlanTemplateCatalog
```

Two aggregates, each changed in its own methods only:

- **`Case`**: an opaque patient reference, the primary diagnosis, the discharge date, and where follow-up stands.
- **`CarePlan`**: the milestones of one template version for one case (it references the case by `CaseId`), and
  where each milestone stands. `Milestone` is an entity inside the plan: only the plan changes it.

The domain is pure .NET: no ASP.NET Core, EF Core, messaging or clock. Every command takes the current time as a
`DateTimeOffset now` argument; the application layer passes `TimeProvider.GetUtcNow()`. Calendar dates (discharge
and due dates) are `DateOnly`, compared with the calendar date of `now` in its own offset.

### Results and errors

The domain never throws for invalid input or a broken rule. Each command returns a C# 15 **union**:

- `Result<T>` holds either the value (`T`) or a `DomainError`. Most commands return
  `Result<Transition<TStatus>>`, the status before and after.
- `CompleteMilestoneResult` holds `CompletionRecorded`, `AlreadyCompleted` or a `DomainError`.

A `switch` over a union's cases is exhaustive without a default arm. `DomainError` is a closed record hierarchy (a
private constructor and sealed nested records); the API layer maps each kind to one status code:

| `DomainError` | Meaning | HTTP (#63, #64) |
|---|---|---|
| `ValidationFailed(Field, Problem)` | An input value breaks its format or range. Never echoes the value. | 400 |
| `InvalidTransition(Entity, EntityId, From, Action)` | The action is not allowed in the current status of the case, plan or milestone. | 409 |
| `RuleViolated(Rule, Problem)` | The status allows the action, a business rule does not. Rule codes: `care-plan.has-no-milestones`, `care-plan.belongs-to-another-case`, `milestone.not-yet-due`. | 409 |
| `NotFound(Entity, EntityId)` | The command names a milestone the plan does not have. | 404 |

A refused command changes nothing and raises no event. A `null` argument is a programming error and throws
`ArgumentNullException`.

### Value objects

Each value object has a private constructor and a `Create` factory that returns `Result<T>`. None has a public
setter or a public constructor.

| Value object | Rule | Normalization |
|---|---|---|
| `PatientRef` | `PT-` followed by 6 to 10 digits, for example `PT-000123`. A synthetic surrogate (ADR-010), never a name or medical record number. | Trimmed, upper-cased |
| `DiagnosisCode` | ICD-10-CM shape: `^[A-Z][0-9][0-9AB](\.[0-9A-Z]{1,4})?$`, for example `I50.9`, `M1A.0710`, `U07.1`. The format is checked, not the code set. `Category` is the first three characters. | Trimmed, upper-cased; `I509` becomes `I50.9` |
| `DischargeDate` | Not after today and not more than 365 days before today, where today is the calendar date of `now`. | — |
| `Reason` | 1 to 500 characters of free text: why a case is on hold, a milestone skipped or a plan canceled. Stored, never put in an event. | Trimmed |
| `TemplateRef` | A template code (lower-case kebab-case, at most 64 characters, for example `heart-failure`) and a version of 1 or higher. | Code trimmed |
| `MilestoneDefinition` | A milestone code (kebab-case), a title of 1 to 200 characters, a `MilestoneKind` and a due date. `DueAfterDischarge` computes the due date as 0 to 365 days after discharge. | Trimmed |
| `MilestoneSource` | What completed a milestone: `Manual`, or a task or appointment with a non-empty id. | — |

## Case

```mermaid
stateDiagram-v2
    [*] --> Open: Open (intake)
    Open --> Active: Activate (care plan activated)
    Active --> OnHold: PutOnHold (reason)
    OnHold --> Active: Resume
    Open --> Closed: Close (outcome)
    Active --> Closed: Close (outcome)
    OnHold --> Closed: Close (outcome)
    Active --> Readmitted: MarkReadmitted
    OnHold --> Readmitted: MarkReadmitted
    Closed --> [*]
    Readmitted --> [*]
```

| From \ action | `Activate` | `PutOnHold` | `Resume` | `Close` | `MarkReadmitted` |
|---|---|---|---|---|---|
| **Open** | Active | 409 | 409 | Closed | 409 |
| **Active** | 409 | OnHold | 409 | Closed | Readmitted |
| **OnHold** | 409 | 409 | Active | Closed | Readmitted |
| **Closed** (terminal) | 409 | 409 | 409 | 409 | 409 |
| **Readmitted** (terminal) | 409 | 409 | 409 | 409 | 409 |

`Case.TargetStatus(from, action)` is this table in code. Invariants:

- `HoldReason` is set exactly while the case is OnHold; `Resume` and the terminal transitions clear it.
- `Outcome` (a `CaseOutcome`: `GoalsMet`, `PatientDeclined`, `CareTransferred`, `LostToFollowUp`,
  `AdministrativeClosure`) is set exactly when the case is Closed. An undefined outcome is a `ValidationFailed`.
- `EndedAt` is set exactly when the case is terminal; `StatusChangedAt` records the last transition.
- Patient reference, primary diagnosis and discharge date never change after intake.

## Care plan

```mermaid
stateDiagram-v2
    [*] --> Draft: CreateDraft (template + milestones)
    Draft --> Active: Activate (at least one milestone)
    Draft --> Canceled: Cancel (reason)
    Active --> Canceled: Cancel (reason)
    Active --> Completed: automatic, when the last milestone is terminal
    Completed --> [*]
    Canceled --> [*]
```

| From \ action | `Activate` | `Cancel` | (automatic) |
|---|---|---|---|
| **Draft** | Active, or `RuleViolated` `care-plan.has-no-milestones` | Canceled | — |
| **Active** | 409 | Canceled | Completed when every milestone is terminal |
| **Completed** (terminal) | 409 | 409 | — |
| **Canceled** (terminal) | 409 | 409 | — |

A plan is created as a Draft from a `TemplateRef` and a list of at most 50 `MilestoneDefinition`s, usually from a
template ([Care plan templates](#care-plan-templates)). The plan records the template version it was created from.
The milestones keep the template's order and are fixed once the plan exists.

Invariants:

- **Auto-completion.** An Active plan is Completed if and only if all its milestones are terminal. The plan checks it
  after every milestone change and raises `CarePlanCompleted` in the same command. A plan that was never activated
  is never Completed.
- Milestones change only while the plan is Active. In a Draft every milestone is Pending. The one exception is the
  [late completion](#late-completion) of a missed milestone, which also applies to a Completed plan and leaves the plan
  Completed (a resolved milestone becomes another resolved milestone).
- Canceling leaves the milestones as they are.
- `ActivatedAt` is set on activation, `EndedAt` exactly when the plan is terminal, and `CancellationReason` exactly
  when it is Canceled.

## Milestone

```mermaid
stateDiagram-v2
    [*] --> Pending
    Pending --> Due: MarkMilestoneDue (on or after the due date)
    Pending --> Completed: CompleteMilestone (source)
    Due --> Completed: CompleteMilestone (source)
    Pending --> Skipped: SkipMilestone (reason)
    Due --> Skipped: SkipMilestone (reason)
    Due --> Missed: MarkMilestoneMissed
    Missed --> Completed: CompleteMilestone (task or appointment, late)
    Completed --> [*]
    Skipped --> [*]
```

| From \ action | `MarkMilestoneDue` | `CompleteMilestone` | `SkipMilestone` | `MarkMilestoneMissed` |
|---|---|---|---|---|
| **Pending** | Due, or `RuleViolated` `milestone.not-yet-due` before the due date | Completed | Skipped | 409 |
| **Due** | 409 | Completed | Skipped | Missed |
| **Completed** (terminal) | 409 | `AlreadyCompleted` (no change) | 409 | 409 |
| **Missed** (resolved) | 409 | Completed from a task or appointment (late completion); 409 from a coordinator | 409 | 409 |
| **Skipped** (terminal) | 409 | 409 | 409 | 409 |

Completed, Missed and Skipped are **resolved**: `Milestone.IsTerminal` is true for them, and the plan completes when
every milestone is resolved. Completed and Skipped never change again; Missed changes only by a late completion.

Every milestone command goes through the plan, which checks in this order: the milestone exists (`NotFound`), then
the plan is Active (`InvalidTransition` with `Entity = "CarePlan"`), then the milestone's own transition
(`InvalidTransition` with `Entity = "Milestone"`).

**Idempotent completion.** Completing a milestone that is already Completed returns `AlreadyCompleted` with the
first completion's source and time, changes nothing and raises no event. This check comes before the plan-status
check, so it also holds after the plan has completed or been canceled. #65 relies on it: a redelivered
`task-completed` or `appointment-completed` event is harmless. Completing a Skipped milestone is an `InvalidTransition`.

### Late completion

A missed milestone is not the end of the follow-up ([#79](https://github.com/artemsemdev/CareBridge/issues/79)).
When the scheduler marks a milestone Missed, monitoring raises a High `missedMilestone` alert, coordination turns it into
a `missed-milestone-follow-up` task that carries the `milestoneId`, and the coordinator who completes that task reports
the follow-up done through `task-completed`. `CompleteMilestone` with a **task or appointment** source then moves the
milestone **Missed → Completed**:

- `MilestoneCompleted.From` is `Missed`, so the domain event says it was a late completion; `CompletedBy` is the task or
  appointment and `ResolvedAt` the completion time. `BecameDueAt` stays. The integration event is the ordinary
  `milestone-completed`, which follows the milestone's `milestone-missed`: the event history keeps both facts.
- It applies while the plan is **Active**, and also when the plan is **Completed**, which it is when the missed
  milestone was the last open one. The plan stays Completed (`EndedAt` unchanged, no second `CarePlanCompleted`).
  A **Canceled** plan refuses it (`InvalidTransition` for the plan): its case was closed or readmitted.
- A **coordinator** cannot complete a missed milestone (`409` from the API, as before): the follow-up task is the
  record of what was done, so a late completion always names it. Skipped stays final.
- It is idempotent like any completion: a second `task-completed` for the milestone is `AlreadyCompleted`.
- The open `missedMilestone` alert is not resolved by it: monitoring does not consume `milestone-completed`, and the
  coordinator resolves the alert with a note (see the [monitoring README](../Monitoring/README.md#missed-milestones)).

The [milestone scheduler](#milestone-scheduler) decides when to mark milestones due and when a due milestone counts as
missed; the domain only refuses to mark one due before its due date.

## Care plan templates

Templates are data, not code ([#62](https://github.com/artemsemdev/CareBridge/issues/62)): one JSON file per template
version in [`CareManagement.Domain/Templates/`](CareManagement.Domain/Templates/). The project embeds every
`Templates/*.json` file through a wildcard, and `CarePlanTemplateCatalog.LoadEmbedded()` loads every embedded
template, so **adding a template or a new version is adding a file**: no code, no project file, no list to update.
`EmbeddedTemplatesTests` proves it: the files on disk, the embedded resources and the loaded templates are the same set.

| Template | Selected by (ICD-10-CM prefixes) | Milestones |
|---|---|---|
| `general` | Fallback: any diagnosis no other template claims | Outreach call (2 days), first home reading (3), follow-up appointment (7), plan review (14), 30-day completion (30): the v0.6 schedule |
| `heart-failure` | `I50`, `I11.0`, `I13.0`, `I13.2` | 48-hour call, medication reconciliation, daily weight self-monitoring, warning-sign and diet education, cardiology follow-up, 30-day review |
| `copd` | `J43`, `J44` | 48-hour call, inhaler technique education, medication reconciliation, pulmonology follow-up, pulmonary rehabilitation referral, 30-day review |
| `post-surgical` | `Z47.1`, `Z48`, `T81.4` | Wound care education, 48-hour call, pain medication review, wound check, surgical follow-up, 30-day review |

The clinical content is **illustrative, synthetic and generic: it is not clinical guidance**. The templates show the
mechanism; a real deployment gets its pathways from its clinicians.

### File format

`<code>.v<version>.json`, for example `heart-failure.v1.json`, checked by
[`care-plan-template.schema.json`](CareManagement.Domain/Templates/care-plan-template.schema.json) in the same
folder. Each template file points at the schema with `"$schema"`, so editors validate and complete it. The schema
lives next to the templates rather than in `contracts/` (which holds integration events other contexts consume): a
template is internal data of this context, and the schema belongs with the files it describes. It is not embedded.

```json
{
  "$schema": "./care-plan-template.schema.json",
  "code": "heart-failure",
  "version": 1,
  "title": "Heart failure post-discharge follow-up",
  "diagnosisPrefixes": ["I50", "I11.0"],
  "milestones": [
    { "code": "follow-up-call-48h", "title": "Follow-up phone call within 48 hours of discharge", "kind": "PhoneCall", "dueAfterDays": 2 }
  ]
}
```

| Property | Rule |
|---|---|
| `code` | The `TemplateRef` code: lower-case kebab-case, at most 64 characters; the same in every version. |
| `version` | An integer of 1 or higher. Together with `code` it must match the file name. |
| `title` | 1 to 200 characters. |
| `diagnosisPrefixes` | Required, `[]` for none. ICD-10-CM codes or prefixes of them in upper-case dotted form (`I50`, `I50.2`, `J`), each listed once. |
| `milestones` | 1 to 50 (`CarePlan.MaxMilestones`), in plan order. Each has a `code` (kebab-case, unique in the template), a `title` (1 to 200 characters), a `kind` (a `MilestoneKind` name, exact case) and `dueAfterDays` (0 to 365, days after the discharge date). |

### Loading and validation

The catalog parses the files with `System.Text.Json` (source-generated, base class library only) and checks every
file against the model's own rules (`TemplateRef.Create`, `MilestoneDefinition.Create`, the due-date range and the
milestone limit), strictly: an unknown or repeated property, a number where text belongs or a kind in the wrong case
is an error. Across files it checks that each code and version is defined once, that the `general` fallback exists,
and that no two templates claim the same prefix in their latest versions (selection would be ambiguous).

A broken template **fails the load** with a `CarePlanTemplateException` that lists every problem, each naming the
file and property, for example:

```text
The care plan templates are invalid (2 problem(s)):
- copd.v2.json: milestones[1].dueAfterDays: A milestone falls due 0 to 365 days after discharge.
- The diagnosis prefix J44 is claimed by more than one template: asthma@1, copd@2. Each prefix selects one template.
```

The host loads the catalog once at startup and registers it as a singleton (#63), so a broken template stops the
service before it serves a request. The tests load the shipped templates on every run, so a broken file fails CI
first. A broken template is a defect in shipped data, not invalid input, so it throws instead of returning a
`DomainError`.

### Selection

`CarePlanTemplateCatalog.SelectFor(diagnosis)` picks the template for a new plan:

1. Only the **latest version** of each template takes part.
2. The template with the **longest prefix** of the normalized diagnosis code wins: with `I50` and `I50.2` configured,
   `I50.22` selects the `I50.2` template and `I50.9` the `I50` one.
3. When no prefix matches, the **`general`** template is used.

### Versioning on plans

`template.Instantiate(dischargeDate)` returns a `Result<CarePlanTemplateInstance>`: the template's `TemplateRef` and
one `MilestoneDefinition` per milestone, due `dueAfterDays` after discharge. `instance.CreateDraft(caseId, now)` (or
`CarePlan.CreateDraft` with the same arguments) creates the plan, which stores the `TemplateRef`; `CarePlanDrafted`
carries the code and version.

To change a template, add a file with the next version (`copd.v2.json`) and keep the old one. New plans use the
new version; existing plans keep their milestones and their recorded `TemplateRef`, which
`CarePlanTemplateCatalog.Find(plan.Template)` still resolves. Never edit a version that plans may already use.

To add a template: add `<code>.v1.json` with its prefixes, run the tests, and accept the new snapshot that
`TemplateSnapshotTests` writes (`tests/CareManagement.Domain.Tests/Templates/Snapshots/`, reviewed in the pull request).

## Cross-aggregate policy

`CaseLifecyclePolicy` holds the rules that span a case and its plan. Each method checks both aggregates first and
changes them only when every check passes, so a refused command leaves both untouched. The application layer loads
both aggregates, calls the policy and saves both in **one transaction** (#63); there is no event hop between them.

| Method | Preconditions | Effect |
|---|---|---|
| `ActivateCarePlan(case, plan, now)` | The plan belongs to the case; the plan is a Draft with at least one milestone; the case is Open. | Plan Draft → Active and case Open → Active. |
| `CloseCase(case, plan?, outcome, now)` | The plan, if given, belongs to the case; the case is Open, Active or OnHold. | Case → Closed with the outcome; a Draft or Active plan → Canceled ("The case was closed."). A Completed or Canceled plan is left alone. |
| `MarkCaseReadmitted(case, plan?, now)` | The plan, if given, belongs to the case; the case is Active or OnHold. | Case → Readmitted; a Draft or Active plan → Canceled ("The patient was readmitted."). |

Putting a case on hold or resuming it does not change the plan: milestones keep falling due, and coordinators decide
whether to skip them. Calling `Case.Activate`, `Case.Close` or `Case.MarkReadmitted` directly skips the plan side of
these rules, so the application layer always goes through the policy.

## Domain events

Aggregates record domain events; the application layer dequeues them with `DequeueDomainEvents()` after a command
and maps them to [integration events](#integration-events). They are in-process facts, not contracts. They carry identifiers, codes,
statuses and dates only: never a reason, title, diagnosis or other free text. `ModelShapeTests` checks this by
reflection.

| Event | Raised when | Payload (besides `OccurredAt`) |
|---|---|---|
| `CaseOpened` | `Case.Open` | `CaseId`, `PatientRef`, `DischargedOn` |
| `CaseStatusChanged` | Every successful case transition | `CaseId`, `From`, `To`, `Outcome` (when closed) |
| `CarePlanDrafted` | `CarePlan.CreateDraft` | `CarePlanId`, `CaseId`, `TemplateCode`, `TemplateVersion` |
| `CarePlanActivated` | Draft → Active | `CarePlanId`, `CaseId` |
| `CarePlanCompleted` | Active → Completed (automatic) | `CarePlanId`, `CaseId` |
| `CarePlanCanceled` | Draft/Active → Canceled | `CarePlanId`, `CaseId`, `From` |
| `MilestoneBecameDue` | Pending → Due | `CarePlanId`, `CaseId`, `MilestoneId`, `MilestoneCode`, `DueOn` |
| `MilestoneCompleted` | Pending/Due → Completed, or Missed → Completed ([late completion](#late-completion)) | `CarePlanId`, `CaseId`, `MilestoneId`, `MilestoneCode`, `From`, `Source` |
| `MilestoneSkipped` | Pending/Due → Skipped | `CarePlanId`, `CaseId`, `MilestoneId`, `MilestoneCode`, `From` |
| `MilestoneMissed` | Due → Missed | `CarePlanId`, `CaseId`, `MilestoneId`, `MilestoneCode`, `DueOn` |

When the last milestone resolves, the milestone event comes first and `CarePlanCompleted` second.

## Persistence

The domain model has no persistence concerns: aggregates and the milestone have private parameterless constructors for
materialization, state changes only through private setters, and `CarePlan.Milestones` is a read-only view of the
private `_milestones` field (`ModelShapeTests`). `CareManagementDbContext` (database `care_management`, connection
string `care-management-db`) maps them in `CareManagement.Api/Infrastructure/Persistence`, with the CareBridge
conventions of the data building block: snake_case names, enums as text, UTC timestamps, the audit columns and
PostgreSQL's `xmin` as the concurrency token of every row
([data access](../../../docs/developer/data-access.md)).

| Table | Rows | Notes |
|---|---|---|
| `cases` | `Case` | `PatientRef`, `DiagnosisCode` and `DischargeDate` are complex properties (one column each), so the list can filter and sort on them; `HoldReason` is a converted `Reason`. `status_rank` is a stored generated column (a shadow property): the status's position in the list's lifecycle order. |
| `care_plans` | `CarePlan` | `TemplateRef` as `template_code` and `template_version`; a foreign key to `cases` (restrict). |
| `milestones` | `Milestone` | Owned by the plan through `_milestones` (cascade); a shadow `position` keeps the template's order, unique per plan; `MilestoneSource` as `completed_by_kind` and `completed_by_reference_id`. |

Indexes serve the case list ([API](#api)), one per sort key, each ending with the id that breaks ties (PostgreSQL scans
a B-tree index both ways, so one index serves a sort ascending and descending): `ix_cases_discharge_date_id` (the
default order and the discharge date sorts), `ix_cases_opened_at_id` (the opened-date sorts) and
`ix_cases_status_rank_id` (the status sorts, on the generated `status_rank`). `ix_cases_status_discharge_date_id`
serves the status filter in the default order and `ix_cases_patient_ref` (`text_pattern_ops`) the prefix search. A
status filter combined with the opened-date sort has no index of its own: the planner filters while it walks
`ix_cases_opened_at_id`, or sorts the matching rows, which is cheap at a caseload's size and not worth a fourth
composite index. `ix_milestones_open_due_date` is a partial index on
the due date of the milestones that can still move (`status IN ('Pending', 'Due')`), for the
[milestone scheduler](#milestone-scheduler)'s query. A model change needs a migration
(`HostWiringTests.Migrations_MatchTheModel` fails without one):

```bash
dotnet ef migrations add <Name> --project src/Contexts/CareManagement/CareManagement.Api \
  --output-dir Infrastructure/Persistence/Migrations
```

**Concurrency.** A case's ETag is its row's `xmin`, which PostgreSQL changes with every update and EF Core reads back
after every save: no extra column, and a change the API did not make (a migration, a manual fix) also changes it. A
transition checks `If-Match` against it and EF Core's `WHERE xmin = ...` catches a writer that slipped in between;
both answer `412`. Plans and milestones have their own `xmin` tokens, so a change to a plan in the same transaction is
checked as well.

A care plan's ETag is the `xmin` of its `care_plans` row, and that row is the version of the **whole aggregate**: when a
milestone changes, `CareManagementDbContext` updates its plan's row too (`updated_at`, through
`CarePlanConfiguration.VersionPlansWithChangedMilestones`). Without it, two coordinators completing the last two open
milestones at the same time would each update only their own milestone row, both saves would succeed, each would have
seen the other milestone still open, and the plan would never complete. With it, the second save fails on the plan's
`WHERE xmin = ...`. The case and its plan are separate aggregates with separate ETags: a milestone change does not change
the case's ETag.

## API

`CareManagement.Api` serves `/api/v1/cases` and, per case, `/api/v1/cases/{id}/care-plan`; through the BFF the SPA calls
them as `/api/care-management/v1/...` (ADR-018). Every endpoint needs a token for the audience
`carebridge-care-management` and a permission (`AuthorizationMatrixTests`, ADR-018 §4):

| Endpoint | Permission | What it does |
|---|---|---|
| `POST /api/v1/cases` | `cases.write` | Intake. Opens the case, selects its care-plan template from the catalog, creates the plan and activates it with `CaseLifecyclePolicy.ActivateCarePlan`, in one transaction: the new case is **Active**. `201` with `Location`, `ETag` and the case with its plan. An `Idempotency-Key` makes retries safe: a repeat replays the first response, `ETag` included. The optional `id` (#99) opens the case with an id the caller chose, so the synthetic data generator can recreate the demo's fixed ids ([Demo data](../../../docs/developer/demo-data.md)): an empty GUID is a `400` on `id`, and an id that a case already has is a `409` (rule `case.id-taken`). Without it, intake generates a version 7 UUID. |
| `GET /api/v1/cases` | `cases.read` | The caseload in pages (cursor pagination). `sort` ([API conventions, "Sorting"](../../../docs/developer/api-conventions.md#sorting)): `-dischargeDate` (the default, newest discharge first), `dischargeDate`, `-openedAt`, `openedAt`, `status` or `-status`; anything else is a `400` on `sort`. `status` follows the lifecycle, not the alphabet: open, active, onHold, readmitted, closed (`CaseListSort.StatusOrder`: the states a case passes through while it is followed up, then the terminal ones, readmitted, an adverse end, before closed). The id breaks ties in the sort's direction, so every order is total and pages never overlap or skip. The cursor holds the sort, its value and the id: a cursor used with another sort is a `400` on `cursor`. Filters combine with AND: `status` (repeat it for several), `dischargedFrom` and `dischargedTo` (inclusive), `patientRef` (a prefix such as `PT-0001`, case-insensitive). Each item carries `openedAt`. |
| `GET /api/v1/cases/{id}` | `cases.read` | One case with its current care plan and milestones, and its `ETag`. |
| `POST /api/v1/cases/{id}:transition` | `cases.write` | `{ "action": "putOnHold" \| "resume" \| "close" \| "markReadmitted", "reason"?, "outcome"? }`. `If-Match` is required. `reason` goes with `putOnHold` only, `outcome` with `close` only. Closing and readmission cancel the care plan in the same transaction (`CaseLifecyclePolicy`). |
| `GET /api/v1/cases/{id}/care-plan` | `careplans.read` | The case's current plan in full: template code and version, status, dates, cancellation reason, `progress` (milestones per status) and every milestone with its kind, due date, status, `becameDueAt`, `resolvedAt`, `completedBy` (`{ kind, referenceId }`) and `skipReason`. `ETag` is the plan's version. `404` when the case does not exist or has no plan. |
| `POST /api/v1/cases/{id}/care-plan/milestones/{milestoneId}:complete` | `careplans.write` | Completes a pending or due milestone. The body is optional: none (or `{}`) is a coordinator's completion (`manual`); `{ "source": "task" \| "appointment", "referenceId": "<uuid>" }` records the task or appointment that did it. `If-Match` with the plan's ETag is required. Returns the plan and its new ETag. |
| `POST /api/v1/cases/{id}/care-plan/milestones/{milestoneId}:skip` | `careplans.write` | `{ "reason": "..." }` (1 to 500 characters, required): skips a pending or due milestone that does not apply. `If-Match` with the plan's ETag is required. Returns the plan and its new ETag. |

The transition and the milestone commands are custom methods (`{id}:transition`, `{milestoneId}:complete`,
`{milestoneId}:skip`, AIP-136): a verb on a resource instead of a `PATCH` of its status, matched by ASP.NET Core routing as
a complex segment. The milestone commands run through `Features/Shared/MilestoneCommandRunner.cs`: load the plan, check
`If-Match`, run the domain command, save the plan and its milestones in one transaction. The plan completes itself when
the last open milestone is completed or skipped (or missed), in the same transaction. Errors are RFC 9457 problems
(`Features/Shared/DomainProblems.cs`):

| Status | When |
|---|---|
| `400` | A field or parameter is missing or invalid; `errors` names it in camelCase. |
| `404` | The case does not exist, it has no care plan, or the plan has no milestone with that id (`DomainError.NotFound`). |
| `409` | The case's or plan's status does not allow the change, for example a milestone of a canceled or completed plan, or completing a skipped or missed milestone (`DomainError.InvalidTransition`), or a rule refuses it (`RuleViolated`, with the rule in `rule`). |
| `412` | `If-Match` is not the current `ETag` of the case or plan (it changed since it was read, also when the conditional save finds a concurrent change); the response carries the current `ETag`. |
| `428` | `If-Match` is missing. |

**Idempotent completion.** Completing a milestone that is already completed changes nothing and returns `200` with the
plan as it is (the domain's `AlreadyCompleted`), the first completion's source and time unchanged. That holds even with
a stale `If-Match`: RFC 9110 (section 13.1.1) lets a server answer `2xx` instead of `412` when the requested change has
evidently been made already, so a client that retries a completion whose response it lost gets the plan back. Skipping
is not idempotent in the domain (skipping a skipped milestone is a `409`), so a stale `If-Match` on `:skip` is always a
`412`.

Enums are camelCase strings in JSON (`onHold`, `goalsMet`). The OpenAPI document has an example for every request and
response; its snapshot `contracts/openapi/care-management.v1.json` is the contract the SPA generates its client from
([API conventions, section 6](../../../docs/developer/api-conventions.md#6-openapi-and-scalar)). After an API change:

```bash
CAREBRIDGE_EXPORT_OPENAPI=true dotnet test tests/CareManagement.Api.Tests --filter "FullyQualifiedName~OpenApiSnapshotTests"
```

Every command publishes its [integration events](#integration-events) in the transaction that saves it.

## FHIR R4 facade

A hospital system can send a discharge as FHIR R4 instead of the REST API's JSON
([ADR-022](../../../docs/decisions/022-fhir-r4-facade-with-the-firely-sdk.md), #114). The facade lives in
`Features/Fhir` (the CapabilityStatement, its endpoints), `Features/FhirIntake` (the Bundle rules and the intake) and
`Features/FhirExport` (the CarePlan export, below), and parses and serializes with the Firely SDK (`Hl7.Fhir.R4`)
through the building block [`CareBridge.BuildingBlocks.Fhir`](../../BuildingBlocks/CareBridge.BuildingBlocks.Fhir/README.md) (FHIR JSON, `OperationOutcome`s,
the export's search). It is mapped at
`/fhir/r4`, outside `/api/v1` and its OpenAPI document; through the BFF the path is the same
([BFF, FHIR routes](../../Bff/CareBridge.Bff/README.md#fhir-routes)).

| Endpoint | Permission | What it does |
|---|---|---|
| `GET /fhir/r4/metadata` | `cases.read` | The CapabilityStatement of the whole `/fhir/r4` base: FHIR 4.0.1, JSON only, the transaction interaction, what is read from Patient, Encounter and Condition, and the read and search of each exported type (`CarePlan`, `Task`, `Observation`), whichever context serves it. Snapshot: `tests/CareManagement.Api.Tests/Fhir/Snapshots/CapabilityStatement.verified.json`. |
| `POST /fhir/r4` | `cases.write` | The FHIR transaction interaction: a discharge Bundle. |
| `POST /fhir/r4/Bundle` | `cases.write` | The same intake under the resource type's name. |

**The Bundle.** `type` is `transaction`, with 1 to 50 entries, each a `POST` of its resource type (`request.url` is
`Patient`, `Encounter` or `Condition`) with a unique `fullUrl`. It holds:

- exactly one **Patient** with exactly one identifier of the system
  `https://carebridge.example/fhir/sid/patient-ref`: the patient reference (`PT-` and 6 to 10 digits). Nothing else of
  the Patient is read or kept;
- exactly one **Encounter**, `finished`, whose `subject` is the Patient's `fullUrl`. `period.end` is the discharge
  date (its date part), within the intake rule of `POST /api/v1/cases` (not in the future, at most 365 days ago);
- one or more **Conditions** about the Patient (and, when `encounter` is set, the Encounter), not `refuted` or
  `entered-in-error`, each with an ICD-10-CM coding (`http://hl7.org/fhir/sid/icd-10-cm`) whose code is in the value
  set `https://carebridge.example/fhir/ValueSet/discharge-diagnoses`
  (`Features/FhirIntake/discharge-diagnoses.valueset.json`, embedded in the assembly and loaded at start). The primary
  diagnosis is the Condition the Encounter's `diagnosis` ranks 1, or the only Condition.

**The value set** is a curated subset of ICD-10-CM, 25 codes: the heart-failure, COPD and post-surgical codes the
care-plan templates select on (I50.x, I11.0, I13.0, J43.9, J44.x, Z47.1, Z48.812, Z48.815, T81.41XA) and common
discharge diagnoses that take the general plan (A41.9, E11.65, E11.9, I21.4, I63.9, J18.9, N17.9, N39.0). The codes
and their displays come from the public ICD-10-CM code set (US NCHS); it is a demo list, not a clinical value set.
`DischargeDiagnosisValueSetTests` checks that every code is a valid `DiagnosisCode` and that every template's codes are
reachable.

**The intake.** A Bundle that passes becomes an `OpenCaseRequest` for the REST API's intake handler (`OpenCaseHandler`):
the same domain rules, transaction, outbox events (`case-opened`, `case-status-changed`, `care-plan-activated`) and
template selection as `POST /api/v1/cases`. The handler is resolved only after the Bundle passed, so a refused Bundle
never reaches the database. The answer is `200` with a `transaction-response` Bundle: one entry per request entry, in
order, each `201 Created` with an informational `OperationOutcome` that says what was kept (the case id, the discharge
date, the care plan). No FHIR resource is stored, and nothing of the Bundle is logged. An `Idempotency-Key` works as on
the REST API: a retry replays the first response.

**Errors** are `OperationOutcome`s in `application/fhir+json`, each issue with a FHIR issue type, `diagnostics` and,
where there is one, the FHIRPath of the element at fault in `expression`; the trace id is in the extension
`https://carebridge.example/fhir/StructureDefinition/trace-id`. Diagnostics name elements but never repeat a value
that was sent. `FhirProblemDetailsWriter` turns every other problem under `/fhir/r4` (`401`, `403`, `404`, `405`, a
reused idempotency key, `500`) into an `OperationOutcome` too; the REST API keeps RFC 9457 problems.

| Status | When |
|---|---|
| `400` | The body is not FHIR R4 JSON or not a Bundle: malformed JSON, an unknown element, a missing required element, a bad primitive or a code outside a required binding (the Firely SDK's strict parser). |
| `413` | The body is larger than 1 MiB. |
| `415` | The body is not `application/fhir+json` or `application/json`; FHIR XML is not supported. |
| `422` | The Bundle breaks an intake rule above, the value set included, or the domain refuses a value (the discharge date). |
| `409` | The domain refuses the intake as a conflict (`DomainError.RuleViolated`, `InvalidTransition`). |

**Samples.** [`samples/fhir`](../../../samples/fhir/README.md) has synthetic discharge Bundles that are accepted and,
in `invalid/`, Bundles that are refused. `FhirSampleTests` runs every one through the parser and the rules;
`FhirIntakeTests` posts every valid one to the API on PostgreSQL and checks the case and plan it opens.

### FHIR export: CarePlan

A case's care plan can be read as an R4 `CarePlan` ([ADR-022](../../../docs/decisions/022-fhir-r4-facade-with-the-firely-sdk.md), #115), from
`Features/FhirExport`: `CarePlanFhirSource` reads plans with their milestones and maps the REST API's
`CarePlanResponse` with `CarePlanFhirMapper`, so the export shows what `GET /api/v1/cases/{id}/care-plan` shows, under
the same permission, `careplans.read`. The search returns the case's plans newest first (one per case today), with a
keyset cursor scoped to the case. Read by id is `GET /fhir/r4/{type}/{id}` (`404` `OperationOutcome` for an id that is not a GUID or names nothing); the
search is `GET /fhir/r4/{type}?patient:identifier=https://carebridge.example/fhir/sid/case|{caseId}` with `_count`
(1 to 100, default 25) and the `cursor` of the `next` link, a `searchset` Bundle. Any other parameter is a `400`. The
endpoints come from `MapFhirExport<TSource>` in [`CareBridge.BuildingBlocks.Fhir`](../../BuildingBlocks/CareBridge.BuildingBlocks.Fhir/README.md), are not in
the OpenAPI document, and are declared in the CapabilityStatement that care-management serves for the whole base.

| R4 element | From |
|---|---|
| `id` | the plan id |
| `instantiatesUri` | `https://carebridge.example/fhir/care-plan-template/{template code}/{version}` |
| `status` | Draft `draft`, Active `active`, Completed `completed`, Canceled `revoked` |
| `intent` | `plan` |
| `title` | `Care plan {template code}, template version {version}` |
| `subject` | the patient of the case: `{type: Patient, identifier: {system: https://carebridge.example/fhir/sid/case, value: case id}}`. Not the patient reference, which `careplans.read` does not show |
| `created`, `period` | created; activated to completed or canceled |
| `note` | `Canceled: {reason}` for a canceled plan |
| `activity[]` | one per milestone, in template order |
| `activity.detail.kind` | `Appointment` for an appointment milestone, `Task` for the others |
| `activity.detail.code` | `https://carebridge.example/fhir/CodeSystem/care-plan-milestone`: the milestone code, its title as display |
| `activity.detail.status` | Pending `scheduled`, Due `not-started`, Completed `completed`, Skipped `cancelled`, Missed `stopped` |
| `activity.detail.statusReason` | CareBridge's own status (`https://carebridge.example/fhir/CodeSystem/milestone-status`); text `Skipped: {reason}` for a skipped one |
| `activity.detail.scheduledTiming` | the due date |
| `activity.outcomeReference` | the task that completed it, `Task/{id}` (served by coordination's export); an appointment by identifier (`https://carebridge.example/fhir/sid/appointment`), which is not exported |

## Milestone scheduler

Milestones fall due by the calendar, so something has to move them: `Features/AdvanceMilestones`, the one slice without
an endpoint. A hosted service (`MilestoneSchedulerService`, a `BackgroundService` on a `PeriodicTimer`) runs
`MilestoneScheduler.RunOnceAsync(now)` when the host starts and then every `Interval`:

1. `DueMilestonesQuery` reads, untracked, the next batch of **active** plans that have a milestone to move, with each
   plan's version (`xmin`) as read: a **Pending** milestone whose due date is today or earlier becomes **Due**; a **Due**
   milestone whose due date is more than `GracePeriodDays` ago is **Missed**. With the default grace period of 2 days,
   a milestone due on 1 December is due from 1 December and missed from 4 December.
2. `AdvanceCarePlanHandler` loads each plan in its own scope and transaction, evaluates its milestones again, calls
   `MarkMilestoneDue` and `MarkMilestoneMissed` (both in one run for a pending milestone the scheduler reaches after its
   grace period), and saves **only over the version the query read**. The plan completes itself when the last open
   milestone is missed.
3. A plan that changed in between, by a coordinator or another replica, fails the conditional save: it is skipped,
   logged at debug level, and read again by the next run. Each run handles a plan at most once.

No lock and no leader: every replica of the API runs the scheduler, and optimistic concurrency keeps two runs (or a run
and a coordinator) from overwriting each other; the loser simply does nothing. A failed run is logged as a warning and
the next interval tries again; it never stops the host. Plans that are not active (draft, completed, canceled) are left
alone. Putting a case on hold does not stop its milestones from falling due (see [Cross-aggregate
policy](#cross-aggregate-policy)).

**Dates are UTC.** Due dates are calendar dates without a time zone (discharge date plus the template's offset), and the
scheduler's "today" is the **UTC** calendar date of the current instant (`MilestoneSchedule.Today`), which is also the
date the domain checks, because the host passes `TimeProvider.GetUtcNow()`. So a milestone becomes due at 00:00 UTC on
its due date, the evening before in the Americas. One clock for every replica and every patient keeps the rule
deterministic and testable; a per-patient or per-organization time zone would need a time zone on the case, which
intake does not collect (yet).

| Setting (`CareManagement:MilestoneScheduler`) | Default | Range |
|---|---|---|
| `Enabled` | `true` | The API tests set it to `false` and drive `RunOnceAsync` themselves. |
| `Interval` | `00:15:00` | 1 second to 1 day |
| `GracePeriodDays` | `2` | 0 to 30 |
| `BatchSize` | `25` | 1 to 500 plans per query |

A setting out of range stops the host at start-up. The scheduler takes the time from `TimeProvider`, so the tests move
it with a `FakeTimeProvider`.

**Telemetry.** Each run is an `AdvanceMilestones` span with the number of plans changed and skipped. On the
`CareBridge.CareManagement` meter, `carebridge.milestones.transitioned` counts milestone status changes by target
status (`carebridge.milestone.status`: `Due` and `Missed` from the scheduler, `Completed` and `Skipped` from
coordinators) and `carebridge.care_plans.completed` counts plans that completed, both after the commit.

## Integration events

`CareManagement.Contracts` holds the events the context publishes (#65); their JSON Schemas are in
[contracts/events](../../../contracts/events/README.md) and the rules they follow in the
[event contract policy](../../../docs/architecture/event-contract-policy.md). Each is a topic
`carebridge.care-management.<event>.v1`.

| Event | Published when | Payload |
|---|---|---|
| `case-opened` | Intake | `caseId`, `dischargedOn`, `openedAt` |
| `case-status-changed` | Every case transition, intake's Open → Active included | `caseId`, `status`, `previousStatus`, `changedAt` |
| `care-plan-activated` | Intake activates the plan | `carePlanId`, `caseId`, `templateCode`, `templateVersion`, `milestones` (`milestoneId`, `milestoneCode`, `kind`, `dueOn`), `activatedAt` |
| `milestone-completed` | A coordinator, a task or an appointment completes a milestone; a task or appointment also completes a missed one ([late completion](#late-completion)) | `milestoneId`, `carePlanId`, `caseId`, `milestoneCode`, `source` (`Manual`, `Task`, `Appointment`), `completedAt`, `taskId`?, `appointmentId`? |
| `milestone-skipped` | A coordinator skips a milestone | `milestoneId`, `carePlanId`, `caseId`, `milestoneCode`, `skippedAt` |
| `milestone-missed` | The [milestone scheduler](#milestone-scheduler) marks a milestone missed | `milestoneId`, `carePlanId`, `caseId`, `milestoneCode`, `dueOn`, `missedAt` |

**PHI-minimized.** The events carry identifiers, codes, statuses and dates (policy, section 4):

- **No patient identifier.** `PatientRef` is the hospital's record number in a real deployment, which the policy
  keeps off the bus, and no consumer needs it: coordination, engagement and insights work per case, and the BFF
  resolves the patient of a case when it builds a screen. A pseudonymous `patientId` can be added later as an optional
  property (an additive change) if a consumer ever needs to group cases by patient.
- **No diagnosis.** The ICD-10 code is clinical data; the care pathway is `templateCode` (`heart-failure`, `copd`, ...),
  which is all a consumer needs to know which plan the patient is on.
- **No free text.** Hold, skip and cancellation reasons, milestone titles and the closure outcome stay in the context.
  `dischargedOn` is a date, which the policy allows.

**Mapping.** `Features/Shared/IntegrationEventMapper.cs` maps the aggregates' domain events, which the handlers dequeue
**before** the commit, and stages the result with `IIntegrationEventPublisher`: the outbox rows are written in the same
`IUnitOfWork` transaction as the aggregates, so an event is published if and only if its change is saved. A refused
command or an idempotent no-op raises no domain event and publishes nothing. `CarePlanDrafted`, `MilestoneBecameDue`,
`CarePlanCompleted` and `CarePlanCanceled` are not published: intake drafts and activates in one transaction, consumers
have the due dates from `care-plan-activated`, completion follows from the milestone events, and a plan is canceled only
when its case is closed or readmitted, which `case-status-changed` says. Each can be added later as a new event type.

**Consumed.** The context subscribes (subscription `care-management`) to coordination's
`carebridge.coordination.task-completed` and `carebridge.coordination.appointment-completed`. Their contracts are in
`Coordination.Contracts`, a contracts-first project of the coordination context ([its README](../Coordination/README.md)):
the producer owns the contract, and coordination's Api (#77, #78) will publish exactly these types. When either event
carries a `milestoneId`, `Features/CompleteMilestoneFromCoordination` completes the milestone through the domain
(`CarePlan.CompleteMilestone` with `MilestoneSource.FromTask` or `FromAppointment`) and cascades `milestone-completed`.
Wolverine's transactional middleware commits the inbox row, the plan and the outbox row in one transaction.

| The event | What happens |
|---|---|
| Completes an open milestone | The milestone is completed with the task or appointment as its source; `milestone-completed` is published. |
| Completes a missed milestone (its follow-up task, #79) | [Late completion](#late-completion): Missed → Completed, also in a plan that completed when the milestone was missed; `milestone-completed` is published. |
| Is delivered again (same message id) | The durable inbox drops it before the handler runs. |
| Is a copy with a new id, or a second task for a completed milestone | `AlreadyCompleted`: nothing is saved or published. |
| Has no `milestoneId` | Dropped (most tasks are not about a milestone). |
| Names a milestone the context does not know, or one of another case | Logged as a warning and dropped: a retry cannot fix it, and dead-lettering a well-formed event from a healthy producer would only page someone. The ids are in the log for investigation. |
| Names a skipped milestone, or a milestone of a canceled plan | The domain refuses it; logged and dropped, nothing changes. A task finished after its case was closed is normal. |
| Carries an empty task or appointment id | A malformed event: `NonTransientMessageException`, dead-lettered at once. |
| Conflicts with a concurrent change to the plan | The `xmin` check fails the save; the messaging retry policy runs the handler again on the current plan. |

`carebridge.milestone_completions.received` on the `CareBridge.CareManagement` meter counts these events by
`carebridge.completion.source` (`Task`, `Appointment`) and `carebridge.completion.outcome` (`Completed`,
`CompletedLate`, `AlreadyCompleted`, `NotLinked`, `UnknownMilestone`, `CaseMismatch`, `NotCompletable`). A completion
logs `{Source} {id} completed milestone {id} of case {id} (it was {From}).` at Information.

**Tracing.** The outbox keeps the trace: Wolverine stores the current activity's W3C `traceparent` on each envelope
(the `parent-id` property on the Service Bus message), and its send spans and the consumer's handler span continue that
trace. So in the Aspire dashboard an intake is one trace from the BFF's request through the API's `OpenCase` span to
the three send spans, and a `task-completed` continues coordination's trace through the handler to the
`milestone-completed` send. `IntegrationEventsTests` and `CoordinationConsumerTests` check both.

## Demo data

The migrator seeds a synthetic caseload into an empty database (`DemoCaseSeeder`, ADR-010): eight cases `PT-900001` to
`PT-900008` with plausible ICD-10-CM diagnoses, opened through the same intake steps as the API (`CaseIntake`) and then
moved through the domain's commands, so every status after intake and every shipped template appears: four Active, one
On hold, one Readmitted and two Closed. Dates count back from today, so the milestones fall due around now.
Coordinators have already worked the follow-up: seven milestones that fell due before today are completed and one is
skipped with a reason, each on its due date. The rest are still pending; the API's milestone scheduler moves them on its
first run, so the demo also shows due milestones and, on the on-hold case, a missed one. It does nothing when the table
already has a case.

The cases have fixed ids, `0190d000-0000-7000-8000-` and the patient reference's digits padded to twelve
(`0190d000-0000-7000-8000-000000900001` for `PT-900001`), so monitoring's demo readings and the device simulator
(`tools/DeviceSimulator`, #73) refer to the same cases without referencing this context. [Demo
data](../../../docs/developer/demo-data.md) is the one list of them.

## Tests

```bash
dotnet test tests/CareManagement.Domain.Tests
dotnet test tests/CareManagement.Api.Tests            # Docker for the [IntegrationFact] tests
dotnet test tests/CareManagement.Integration.Tests    # Docker: PostgreSQL and the Service Bus emulator
```

- **Unit tests** run every allowed and every forbidden transition of the three state machines from a full
  status × action matrix that is written out independently of the code (completion by a coordinator and by a task are
  separate actions, so the late completion is in the matrix), plus the value objects, the policy and the events.
- **Property-based tests** (CsCheck, 1,000 random command sequences each): no sequence reaches an invalid state or
  leaves a resolved state except by a task's late completion of a missed milestone, the case follows the matrix, an
  Active plan is Completed if and only if all its milestones are terminal, replaying the events gives the aggregate's
  current state, and after any sequence every missed milestone is completed late by a task (never by a coordinator)
  unless the plan was canceled, without changing the plan's status. A failure prints a seed;
  add it as `seed:` to replay it.
- **Template tests**: the selection rules (longest prefix, highest version, fallback, resolving an older version),
  load-time validation against synthetic broken templates supplied by the tests, the schema kept in step with the
  loader, and one **Verify snapshot** per shipped template of the plan it creates for a fixed discharge date
  (`Templates/Snapshots/*.verified.json`).

- **API tests** (`CareManagement.Api.Tests`): intake (the case, plan and milestones written by one transaction,
  checked through PostgreSQL's `xmin`), idempotent replay, the template each diagnosis selects, every validation
  error, pagination and each list filter, every transition with `409`, `412` and `428`; the care plan read, completion
  with each source, idempotent re-completion (also with a stale `If-Match`), skipping and its reason rules, `404`, `409`,
  `412` and `428` on the milestone commands, two concurrent completions with the same ETag (one `412`, its retry
  succeeds) and the plan completing through the API; the scheduler with explicit instants and a `FakeTimeProvider`
  (due on the UTC due date, missed after the grace period, terminal milestones untouched, the plan completing when its
  last milestone is missed, a plan changed after the query skipped); the authorization matrix of every endpoint and
  persona, and the OpenAPI snapshot. With Wolverine's transports stubbed and its message tracking: the integration
  events each command stages (none for a refused command or an idempotent re-completion), and the
  `task-completed`/`appointment-completed` handlers invoked in the host (completion, a duplicate, an event without a
  milestone, an unknown milestone, another case's milestone, a canceled plan; the late completion of a missed
  milestone by a task or an appointment, delivered twice, in a plan its miss completed, and refused for a skipped
  milestone, another case and a canceled plan). `IntegrationEventMapperTests` unit-test
  the mapping and that the wire JSON carries no patient reference, diagnosis, title or reason.
- **FHIR tests** (`CareManagement.Api.Tests/Fhir`): the Bundle rules one by one (`DischargeBundleReaderTests`), the
  value set, the parser's issues and their redaction, every sample of `samples/fhir` (`FhirSampleTests`), the
  CapabilityStatement snapshot and every error as an `OperationOutcome` over HTTP without a database
  (`FhirFacadeTests`), and, on PostgreSQL, every valid sample opening its case and plan, the events, idempotent replay
  and refused samples storing nothing (`FhirIntakeTests`). The CarePlan export: every plan status, milestone status,
  kind and source mapped and validated against R4 with the Firely validator (`CarePlanFhirMapperTests`), its `400`,
  `401`, `403` and `404` outcomes and the served CapabilityStatement validated (`CarePlanFhirFacadeTests`), and, on
  PostgreSQL, the read and search of an opened case's plan without its patient reference (`CarePlanFhirExportTests`).
- **Integration tests** (`CareManagement.Integration.Tests`): the migrator on an empty database (migrations, message
  store, demo caseload) and again on a migrated one, and the API connected to the Service Bus emulator, with the
  AppHost's topics for the context and a test-only `test-tap` subscription on each, from which the tests read the
  messages as delivered. `IntegrationEventsTests`: intake delivers its three events with the CloudEvents properties,
  without PHI, in the request's trace (its send spans included); transitions, completion, skipping and the scheduler
  deliver theirs. `CoordinationConsumerTests` put coordination's events on their topics: the milestone is completed
  and `milestone-completed` continues the producer's trace; the same message three times and a copy with a new id
  give one completion, one event and one inbox row; an event for a completed or an unknown milestone changes nothing
  and dead-letters nothing.
- **Contract tests** (`tests/Contracts.Tests`): the schemas, snapshots, compatibility and PHI guard of the events in
  `CareManagement.Contracts` and `Coordination.Contracts`.

## Wire it into the AppHost

`src/AppHost/CareBridge.AppHost/AppHost.cs`:

```csharp
// One topic per event, with a subscription per consuming context (audit stands in until the audit context, M6).
messaging.AddCareBridgeIntegrationEvent<CareManagement.Contracts.CaseOpened>("audit");
// ... CaseStatusChanged, CarePlanActivated, MilestoneCompleted, MilestoneSkipped, MilestoneMissed
messaging.AddCareBridgeIntegrationEvent<Coordination.Contracts.TaskCompleted>("care-management", "audit");
messaging.AddCareBridgeIntegrationEvent<Coordination.Contracts.AppointmentCompleted>("care-management", "audit");

var careManagement = builder.AddCareBridgeContext(
        "care-management",
        apiProjectPath: "../../Contexts/CareManagement/CareManagement.Api/CareManagement.Api.csproj",
        migratorProjectPath: "../../Contexts/CareManagement/CareManagement.Migrator/CareManagement.Migrator.csproj",
        postgres)
    .WithCareBridgeMessaging(messaging)
    .WithCareBridgeIdentity(identity);   // audience carebridge-care-management; in Azure, parameter care-management-api-client-id

bff.WithContextRoute(careManagement.Api);             // /api/care-management/... through the BFF
```

The resources are `care-management-db`, `care-management-migrator` (run to completion before the API starts) and
`care-management`. `identity` is Keycloak in run mode and Entra External ID when published: in Azure the API accepts
tokens with its own app registration's client ID in `aud` (parameter `care-management-api-client-id`) and the BFF's in
`azp`, from the tenant's issuer (#203, [identity](../../../docs/architecture/identity.md#what-the-context-apis-validate)). `infra/azure` has the context's Container App, migration job,
managed identities and role assignments, and the topics and subscriptions in `messaging/messaging.bicep`
(`scripts/ci/verify-azure-infra.sh --update` regenerates it).
