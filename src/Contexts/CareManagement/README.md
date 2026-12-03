# CareManagement

The care-management bounded context ([ADR-014](../../../docs/decisions/014-right-sized-service-decomposition.md)):
a patient's post-discharge case, its care plan and the plan's milestones. It replaces the v0.6 Case Service and Care
Plan Service. The context was scaffolded from the `carebridge-context` template
([templates/carebridge-context](../../../templates/carebridge-context/README.md)) and is built domain-first.

| Project | What it holds | Status |
|---------|---------------|--------|
| `CareManagement.Domain` | The domain model: the `Case` and `CarePlan` aggregates, their state machines, value objects, domain events and the cross-aggregate policy; the care plan templates as data, with diagnosis-driven selection. No infrastructure. | Done ([#61](https://github.com/artemsemdev/CareBridge/issues/61), [#62](https://github.com/artemsemdev/CareBridge/issues/62)) |
| `CareManagement.Api` | The host: vertical-slice features, the `DbContext` and its migrations, messaging and telemetry. | [#63](https://github.com/artemsemdev/CareBridge/issues/63), [#64](https://github.com/artemsemdev/CareBridge/issues/64) |
| `CareManagement.Contracts` | The integration events other contexts consume. The only project they may reference. | [#65](https://github.com/artemsemdev/CareBridge/issues/65) |
| `CareManagement.Migrator` | Applies the migrations, creates Wolverine's message store and seeds. Runs before the API. | [#63](https://github.com/artemsemdev/CareBridge/issues/63) |

Tests: `tests/CareManagement.Domain.Tests` (unit, CsCheck property-based and Verify snapshot tests, ADR-019 layers 1
and 2). Until
the Api and Contracts projects exist, `SolutionLayoutTests.ContextsUnderConstruction` in `tests/Architecture.Tests`
lists the context, so the layout test accepts the Domain project alone
([solution structure, section 5](../../../docs/developer/solution-structure.md#5-architecture-tests)). Every other
architecture rule already runs against `CareManagement.Domain`.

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
- Milestones change only while the plan is Active. In a Draft every milestone is Pending.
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
    Completed --> [*]
    Skipped --> [*]
    Missed --> [*]
```

| From \ action | `MarkMilestoneDue` | `CompleteMilestone` | `SkipMilestone` | `MarkMilestoneMissed` |
|---|---|---|---|---|
| **Pending** | Due, or `RuleViolated` `milestone.not-yet-due` before the due date | Completed | Skipped | 409 |
| **Due** | 409 | Completed | Skipped | Missed |
| **Completed** (terminal) | 409 | `AlreadyCompleted` (no change) | 409 | 409 |
| **Missed** (terminal) | 409 | 409 | 409 | 409 |
| **Skipped** (terminal) | 409 | 409 | 409 | 409 |

Every milestone command goes through the plan, which checks in this order: the milestone exists (`NotFound`), then
the plan is Active (`InvalidTransition` with `Entity = "CarePlan"`), then the milestone's own transition
(`InvalidTransition` with `Entity = "Milestone"`).

**Idempotent completion.** Completing a milestone that is already Completed returns `AlreadyCompleted` with the
first completion's source and time, changes nothing and raises no event. This check comes before the plan-status
check, so it also holds after the plan has completed or been canceled. #65 relies on it: a redelivered
`task-completed` or `appointment-completed` event is harmless. Completing a Missed or Skipped milestone is still an
`InvalidTransition`.

The scheduler (#64) decides when to mark milestones due and when a due milestone counts as missed; the domain only
refuses to mark one due before its due date.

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
and maps them to integration events in #65. They are in-process facts, not contracts. They carry identifiers, codes,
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
| `MilestoneCompleted` | Pending/Due → Completed | `CarePlanId`, `CaseId`, `MilestoneId`, `MilestoneCode`, `From`, `Source` |
| `MilestoneSkipped` | Pending/Due → Skipped | `CarePlanId`, `CaseId`, `MilestoneId`, `MilestoneCode`, `From` |
| `MilestoneMissed` | Due → Missed | `CarePlanId`, `CaseId`, `MilestoneId`, `MilestoneCode`, `DueOn` |

When the last milestone resolves, the milestone event comes first and `CarePlanCompleted` second.

## Persistence readiness

The model is ready for EF Core mapping in #63: aggregates and the milestone have private parameterless constructors
for materialization, state changes only through private setters, and `CarePlan.Milestones` is a read-only view of
the private `_milestones` field. No aggregate, entity or value object has a public setter or a public constructor
(`ModelShapeTests`).

## Tests

```bash
dotnet test tests/CareManagement.Domain.Tests
```

- **Unit tests** run every allowed and every forbidden transition of the three state machines from a full
  status × action matrix that is written out independently of the code, plus the value objects, the policy and the
  events.
- **Property-based tests** (CsCheck, 1,000 random command sequences each): no sequence reaches an invalid state or
  leaves a terminal state, the case follows the matrix, an Active plan is Completed if and only if all its
  milestones are terminal, and replaying the events gives the aggregate's current state. A failure prints a seed;
  add it as `seed:` to replay it.
- **Template tests**: the selection rules (longest prefix, highest version, fallback, resolving an older version),
  load-time validation against synthetic broken templates supplied by the tests, the schema kept in step with the
  loader, and one **Verify snapshot** per shipped template of the plan it creates for a fixed discharge date
  (`Templates/Snapshots/*.verified.json`).

## Wire it into the AppHost

The context has no host yet. #63 adds `CareManagement.Api` and `CareManagement.Migrator` and wires them into the
AppHost with `AddCareBridgeContext("care-management", ...)`, as the
[template README](../../../templates/carebridge-context/README.md#wire-it-into-the-apphost) shows.
