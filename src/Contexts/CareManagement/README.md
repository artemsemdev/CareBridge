# CareManagement

The care-management bounded context ([ADR-014](../../../docs/decisions/014-right-sized-service-decomposition.md)):
a patient's post-discharge case, its care plan and the plan's milestones. It replaces the v0.6 Case Service and Care
Plan Service. The context was scaffolded from the `carebridge-context` template
([templates/carebridge-context](../../../templates/carebridge-context/README.md)) and is built domain-first.

| Project | What it holds | Status |
|---------|---------------|--------|
| `CareManagement.Domain` | The domain model: the `Case` and `CarePlan` aggregates, their state machines, value objects, domain events and the cross-aggregate policy. No infrastructure. | Done ([#61](https://github.com/artemsemdev/CareBridge/issues/61)) |
| `CareManagement.Api` | The host: vertical-slice features, the `DbContext` and its migrations, messaging and telemetry. | [#63](https://github.com/artemsemdev/CareBridge/issues/63), [#64](https://github.com/artemsemdev/CareBridge/issues/64) |
| `CareManagement.Contracts` | The integration events other contexts consume. The only project they may reference. | [#65](https://github.com/artemsemdev/CareBridge/issues/65) |
| `CareManagement.Migrator` | Applies the migrations, creates Wolverine's message store and seeds. Runs before the API. | [#63](https://github.com/artemsemdev/CareBridge/issues/63) |

Tests: `tests/CareManagement.Domain.Tests` (unit and CsCheck property-based tests, ADR-019 layers 1 and 2). Until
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
└── Policies/    CaseLifecyclePolicy: the rules that span a case and its plan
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

A plan is created as a Draft from a `TemplateRef` and a list of at most 50 `MilestoneDefinition`s. Template storage
and selection by diagnosis are [#62](https://github.com/artemsemdev/CareBridge/issues/62); the domain only records
which template version was used. The milestones keep the template's order and are fixed once the plan exists.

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

## Wire it into the AppHost

The context has no host yet. #63 adds `CareManagement.Api` and `CareManagement.Migrator` and wires them into the
AppHost with `AddCareBridgeContext("care-management", ...)`, as the
[template README](../../../templates/carebridge-context/README.md#wire-it-into-the-apphost) shows.
