# Integration Event Contract Policy

**Document type:** Architecture policy
**Last updated:** 2026-12-02
**Implements:** [#40](https://github.com/artemsemdev/CareBridge/issues/40)
**Related:** [ADR-010](../decisions/010-synthetic-data-only.md) (synthetic data only),
[ADR-014](../decisions/014-right-sized-service-decomposition.md) (contexts and communication rules),
[ADR-016](../decisions/016-messaging-wolverine-outbox.md) (messaging, envelope and trace propagation),
[ADR-019](../decisions/019-test-strategy-and-quality-gates.md) and the [test strategy](../testing/test-strategy.md)
(layer 6, contract tests), [rewrite plan](../v2/rewrite-plan.md) finding F10

Integration events are the only types that bounded contexts share (ADR-014, communication rule 5). This policy
defines how an event is shaped, named, versioned and kept free of PHI, and how the build enforces it. It applies to
every type that implements `IIntegrationEvent` in a `<Context>.Contracts` project.

In v0.6, `CaseCreated` broadcast the patient name and diagnosis to every subscriber (F10), the wire name was the CLR
type name, and nothing checked compatibility. This policy fixes all three.

---

## 1. Summary

| Rule | Enforced by |
|---|---|
| Every event is a `public sealed record` in `<Context>.Contracts` with `[IntegrationEvent("carebridge.<context>.<event>", version: N)]`. | `EventContractTests.Events_DeclareAValidAndUniqueWireIdentity` |
| The payload carries identifiers, codes, enums, numbers, booleans and timestamps only. No names, contact details, dates of birth, free text or diagnosis text. | `EventContractTests.Event_CarriesNoPhi`, review |
| Within a version, only optional properties may be added. Anything else is a new version (or a new type name). | `EventContractTests.Schema_IsBackwardCompatibleWithCommittedVersion` |
| Every event version has a committed JSON Schema in `contracts/events/` and a Verify snapshot. | `Schema_IsCommittedAndCurrent`, `Schema_MatchesSnapshot`, `CommittedSchemas_AllBelongToACurrentEvent` |
| Metadata (id, source, time, subject, trace context) travels in the CloudEvents envelope, never in the payload. | `IntegrationEventEnvelope<TEvent>`, review |

## 2. Envelope

`CareBridge.BuildingBlocks.Contracts` defines a [CloudEvents 1.0](https://github.com/cloudevents/spec/blob/v1.0.2/cloudevents/spec.md)
envelope, `IntegrationEventEnvelope<TEvent>`. The event record is the CloudEvents `data`; everything else is
metadata. `IntegrationEventEnvelope.Create(event, time, subject, traceParent)` fills `type`, `dataversion` and
`source` from the event's attribute, so a producer cannot get them wrong.

| CloudEvents attribute | Envelope property | Value | On Azure Service Bus (#39) |
|---|---|---|---|
| `specversion` | `SpecVersion` | `1.0` | Implemented: application property `cloudEvents:specversion` |
| `id` | `Id` | A GUID, by default time-ordered (version 7) | Implemented: `MessageId`, which is the Wolverine envelope id and the inbox de-duplication key (ADR-016) |
| `source` | `Source` | `/carebridge/<context>`, derived from the type name | Implemented: application property `cloudEvents:source` |
| `type` | `Type` | `carebridge.<context>.<event>` | Implemented: application property `cloudEvents:type`; with `dataversion`, the versioned message type alias `<type>.v<version>` in `Subject`, where Wolverine carries the message type (ADR-016 §4) |
| `time` | `Time` | When the event occurred, in UTC | Implemented: application property `cloudEvents:time`, the publish time (Wolverine also records `sent-at`) |
| `subject` | `Subject` | The id of the aggregate the event is about, for example the case id. Never a name. | Not sent yet: the Service Bus `Subject` holds the message type alias. To be mapped to an application property when the first event needs it |
| `datacontenttype` | `DataContentType` | `application/json` | Implemented: `ContentType` |
| `dataversion` (extension) | `DataVersion` | The payload version from the attribute | Implemented: application property `cloudEvents:dataversion` and part of the message type alias |
| `traceparent` ([distributed tracing extension](https://github.com/cloudevents/spec/blob/v1.0.2/cloudevents/extensions/distributed-tracing.md)) | `TraceParent` | The W3C `traceparent` of the producing activity | Implemented: `parent-id`, continued by the consumer span (ADR-016 §5) |

Serialized with `IntegrationEventJson.Options`, an envelope is a structured-mode CloudEvent; see the snapshot in
`tests/Contracts.Tests/Snapshots/IntegrationEventEnvelopeTests.Serialize_WritesStructuredModeCloudEvent.verified.json`.
On the bus, the messaging building block (#39) sends the payload as the message body and the metadata as message
properties (binary mode); [messaging.md](../developer/messaging.md#9-wire-format-scheduling-and-tracing) shows a message
as sent. The library has no dependency on Wolverine or Azure; it is plain .NET.

### Wire format

`IntegrationEventJson.Options` is the one serializer configuration for producers, consumers and the schema export:

- property names are camelCase; enums are written as their member names, never as numbers; numbers are JSON numbers,
  never strings;
- constructor parameters without a default value are required, and non-nullable properties must not be `null`. A
  payload that breaks either rule fails to deserialize, which the messaging building block treats as a non-transient
  contract violation (dead-lettered, not retried; ADR-016 §3);
- unknown properties are ignored, so consumers tolerate the additive changes allowed below.

## 3. Versioning

An event's contract identity is its **type name and version**, declared in `[IntegrationEvent]`. The CLR type name
and namespace are not part of the contract: renaming or moving a record changes nothing on the wire.

### What may change within a version

| Change | Compatible? | Why |
|---|---|---|
| Add an optional property (a constructor parameter with a default, normally `= null`, at the end) | Yes | Old consumers ignore it; new consumers handle its absence. |
| Add a new event type | Yes | Nobody consumes it yet. |
| Rename or move the CLR type, change XML docs | Yes | Not part of the wire contract. |
| Remove or rename a property | **No** | Consumers lose data they read. |
| Change a property's type, format or nullability | **No** | Consumers fail to deserialize, or receive `null` where they did not expect it. |
| Add a required property, or make an optional one required | **No** | Messages from producers still on the old version fail to deserialize. |
| Make a required property optional | **No** | Consumers can no longer rely on it. |
| Add, remove or rename an enum value | **No** | A consumer built against the previous version cannot deserialize an unknown value (the wire format rejects it). If a value set is expected to grow, model it as a `…Code` string with a documented code set instead. |
| Change the type name or the JSON naming of properties | **No** | It is a different contract. |

### Making a breaking change

1. **Decide between a new version and a new type.** If the event still means the same thing, bump the version. If
   the meaning changed (for example, a different trigger), introduce a new type name.
2. **Add a new CLR type** next to the old one, with the same type name and the next version, for example
   `[IntegrationEvent("carebridge.care-management.case-opened", version: 2)] public sealed record CaseOpenedV2(...)`.
   Versions are integers, start at 1, and are never reused.
3. **Export the schema** (section 6) and commit `…case-opened.v2.schema.json`. The v1 schema stays untouched.
4. **Deprecate v1.** The producer publishes both versions during a deprecation window of at least one milestone, so
   consumers can move to v2 independently. Mark v1 as deprecated in the catalog (section 7) and in its XML docs, with
   the planned retirement date.
5. **Retire v1** once every consumer has moved: delete the v1 record and its schema file in the same PR, and add a
   row to [Retired contracts](#8-retired-contracts). `CommittedSchemas_AllBelongToACurrentEvent` fails while a schema
   file has no event, so a version cannot disappear by accident.

### How it is enforced

`Schema_IsBackwardCompatibleWithCommittedVersion` exports the current schema of every event and compares it with
`contracts/events/<type>.v<version>.schema.json`. It reports every removed or renamed property, type, format and
nullability change, required-set change and enum change, recursively through nested records and lists. A new
version has no committed schema yet, so it passes; that is the "unless the version was bumped" escape. The schema
export (section 6) never overwrites a committed schema with a breaking change, so the only way to break a version is
to edit or delete its committed file by hand, which reviewers see in the PR.

## 4. PHI policy

**Principle: minimum necessary.** An event carries the operational state that its consumers need to act
(ADR-014, communication rule 2): identifiers, codes, statuses and timestamps. Anything a consumer needs only to
*display*, such as a patient's name, is resolved at read time by the BFF from the context that owns it, under that
context's authorization rules.

This is minimization, not de-identification. Identifiers and dates still relate to a person, so the bus remains a
protected channel (TLS, managed identity, least-privilege roles). CareBridge processes synthetic data only (ADR-010);
the policy exists so that the architecture would hold up with real data.

### Allowed field kinds

| Kind | C# type | JSON Schema | Naming |
|---|---|---|---|
| Identifier | `Guid` | `string`, `uuid` | `<Thing>Id`. Patients are referenced by the surrogate `patientId`, staff by `<role>UserId`. Never an MRN or another external record number. |
| Code | `string` | `string` | Must end in `Code`, `Codes`, `Key` or `Keys`. The value comes from a documented code set (care pathway, rule, template, milestone, task type). |
| Status or category | `enum` | `string` with `enum` | The enum type lives in the producing context's Contracts project. |
| Timestamp | `DateTimeOffset`, in UTC | `string`, `date-time` | `<Verb>At` |
| Date | `DateOnly` | `string`, `date` | `<Verb>On`. Never a date of birth. |
| Duration | `TimeSpan` | `string` | |
| Number | `int`, `long`, `short`, `byte`, `decimal`, `double` | `integer` / `number` | Counts, scores, sequence numbers |
| Flag | `bool` | `boolean` | |
| Nested record or list | A record of the kinds above, `IReadOnlyList<T>` | `object` / `array` | Plural for lists |

### Not allowed

- **Names of people:** patients, relatives or staff (`PatientName`, `FirstName`, `AcknowledgedBy` as a name).
- **Contact details and location:** email, phone, fax, address, street, city, postal code.
- **Dates of birth and ages**, and other HIPAA identifiers (SSN, MRN, insurance, license or passport numbers).
- **Free text:** notes, comments, descriptions, narratives, titles, subjects, message bodies, diagnosis text.
- **Clinical readings** (observation values and units) unless a consumer needs the value itself. Coded clinical
  values (a care pathway code, a rule code) are allowed when a consumer needs them.
- **Untyped or opaque data:** dictionaries, `object`, `JsonElement`, binary (`byte[]`), `Uri`, and `DateTime` (use
  `DateTimeOffset` in UTC).

### How it is enforced

`Event_CarriesNoPhi` runs `PhiGuard` (`tests/Contracts.Tests/Phi`) on every event, walking the payload exactly as it
is serialized, including nested records and list elements:

1. **Name rule.** A property is rejected if its C# name or its JSON name contains a forbidden word, matched as a
   whole PascalCase or camelCase word: `Name`, `Email`, `Phone`, `Address`, `Street`, `City`, `Postal`, `Dob`,
   `Birth`, `Age`, `Ssn`, `Mrn`, `Insurance`, `Note`, `Notes`, `Comment`, `Description`, `Narrative`, `Text`,
   `Body`, `Message`, `Summary`, `Title`, `Subject` and a few variants (the full list is
   `PhiPolicy.ForbiddenNameWords`). `PostalCode` is rejected even though it ends in `Code`.
2. **Free-text rule.** A `string` is allowed only if the C# name ends in `Code`, `Codes`, `Key` or `Keys`.
3. **Kind rule.** Every other type must be in the allowlist above (`PhiPolicy.AllowedScalarTypes`, enums, records
   and collections of these). Dictionaries, `DateTime` and opaque types are rejected.

The guard is deliberately pragmatic. It cannot tell whether the *value* of a code is free text, or whether a property
called `ReferenceCode` smuggles a name; reviewers own that judgement, using the checklist below. When a field is
justified but trips the guard, add an entry to `PhiPolicy.Default.Exceptions`, keyed as
`<type>.v<version>:<json path>` (for example `carebridge.monitoring.alert-raised.v1:$.ruleText`), with a written
justification that the reviewer accepts in the PR. The list is empty today.

`PhiGuardSelfTests` proves the guard rejects a deliberately leaking fixture (`PatientContacted`: name, email, date of
birth, notes, free text, a nested address, `DateTime`, a dictionary, and a code property serialized as `phone`) and
accepts a clean one.

### Review checklist for a new or changed event

- [ ] Every property is needed by at least one named consumer in the catalog (section 7).
- [ ] No property identifies a person other than through a surrogate `…Id`.
- [ ] Codes come from a documented code set; none of them can hold free text.
- [ ] `subject` is an aggregate id; nothing in the envelope carries PHI.
- [ ] The catalog row, the exported schema and the snapshot are updated in the same PR.

## 5. Naming conventions

| Item | Convention | Example |
|---|---|---|
| Type name | `carebridge.<context>.<event>`, lowercase kebab-case. `<context>` is the ADR-014 context name; `<event>` is `<aggregate>-<past participle>`. | `carebridge.care-management.case-opened` |
| Version | Integer from 1, in the attribute only, never in the type name | `version: 1` |
| Message type name (bus alias) | `<type>.v<version>` | `carebridge.care-management.case-opened.v1` |
| Schema file | `contracts/events/<type>.v<version>.schema.json` | `carebridge.care-management.case-opened.v1.schema.json` |
| Source | `/carebridge/<context>` | `/carebridge/care-management` |
| C# type | `public sealed record` named after the event in PascalCase, without an `Event` suffix. Version 1 has no suffix; later versions end in `V<n>`. Namespace `<Context>.Contracts`. | `CaseOpened`, `CaseOpenedV2` |
| Properties | PascalCase in C#, camelCase on the wire. Required properties are constructor parameters without a default; optional ones have a default and come last. | `Guid CaseId`, `Guid? MilestoneId = null` |
| Identifiers | `<Thing>Id`, `Guid` | `caseId`, `acknowledgedByUserId` |
| Codes | `<Thing>Code`, `string` | `templateCode`, `ruleCode` |
| Timestamps | `<Verb>At`, `DateTimeOffset` in UTC | `openedAt`, `raisedAt` |
| Enums | PascalCase members, written as names | `"severity": "High"` |

The template (`templates/carebridge-context`) generates a compliant sample event:
`[IntegrationEvent("carebridge.<context>.example-item-opened", version: 1)] ExampleItemOpened`, with the context
segment derived from `-n <Name>` in kebab-case. It also generates the event's committed schema in
`contracts/events/` and its snapshot in `tests/Contracts.Tests/Snapshots/`, so the contract tests pass without an
export. Its `OpenExampleItemHandler` publishes the event through the outbox.

## 6. Contract tests and schema export

`tests/Contracts.Tests` is layer 6 of the [test strategy](../testing/test-strategy.md). It references every
`*.Contracts` project under `src/Contexts` and `src/BuildingBlocks` through wildcards, discovers every
`IIntegrationEvent` by reflection, and runs these checks per event (data-driven, like the architecture tests):

| Test | Fails when |
|---|---|
| `Events_DeclareAValidAndUniqueWireIdentity` | An event is not public, has no `[IntegrationEvent]`, has a malformed type name or a version below 1, or shares its type name and version with another event. |
| `Schema_MatchesSnapshot` | The exported schema differs from its Verify snapshot in `tests/Contracts.Tests/Snapshots`. |
| `Schema_IsBackwardCompatibleWithCommittedVersion` | The schema breaks the committed one (section 3). |
| `Schema_IsCommittedAndCurrent` | The committed schema is missing or out of date. |
| `Event_CarriesNoPhi` | The PHI guard reports a property (section 4). |
| `CommittedSchemas_AllBelongToACurrentEvent` | A file in `contracts/events/` belongs to no current event version. |
| `ExportMode_IsNotUsedOnBuildServers` | The export switch is set on a build server. |

Schemas are produced by the built-in `System.Text.Json` `JsonSchemaExporter` with `IntegrationEventJson.Options`, so
they describe the real wire format. Each file starts with `$schema` (draft 2020-12), `$id`
(`urn:carebridge:events:<type>.v<version>`), `title`, `x-cloudevents-type` and `x-dataversion`.

**Regenerating.** After adding an event or making an additive change, run locally and commit the result:

```bash
CAREBRIDGE_EXPORT_EVENT_SCHEMAS=true dotnet test tests/Contracts.Tests
```

This writes missing and outdated schema files and accepts their snapshots. It never writes or accepts a breaking
change. With `CI=true` the switch is ignored and `ExportMode_IsNotUsedOnBuildServers` fails, so CI only compares.

**Self-tests.** A check that compares nothing passes silently, so `tests/Contracts.Fixtures` holds two "commits" of
the same fixture events. `ContractFixture.Baseline` is exported to a temporary folder as the committed contract, and
`ContractFixture.Current` changes it:

| Fixture event | Change | Expected |
|---|---|---|
| `field-removed`, `field-renamed`, `nested-field-removed` | A property removed or renamed, also inside a list of nested records | Rejected (`PropertyRemoved`, `RequiredPropertyAdded`) |
| `type-changed` | `int` to `decimal`, `Guid` to `string` | Rejected (`TypeChanged`, `FormatChanged`) |
| `required-field-added`, `made-optional` | A new required property; a required property made nullable and optional | Rejected |
| `enum-value-removed`, `enum-value-added` | An enum value removed; an enum value added | Rejected |
| `optional-field-added`, `unchanged` (CLR type renamed), `brand-new` | Additive or no wire change | Accepted, and export writes them |
| `version-bumped` | A breaking change declared as version 2 | Accepted; the v1 schema is reported as an orphan |

`CompatibilitySelfTests`, `PhiGuardSelfTests` and `CatalogSelfTests` call the same code that the real tests call.
The fixtures live outside `src/`, so the repository scan never mistakes them for real contracts.

## 7. Planned v2 event catalog

The catalog below is derived from the v0.6 events (`src/shared/CareBridge.Shared.Contracts/Events`, deleted at #89; see
the tag `v0.6-legacy`) and the context
map in ADR-014. It is a plan: each context finalizes its events, exports their schemas and updates its rows when it
is scaffolded (M3 to M6). All events are version 1. Field types use the kinds in section 4; `?` marks an optional
property. Audit and insights subscribe to every event, and the BFF may subscribe to any of them only to push updates
to browsers (ADR-014, rule 3); they are listed as "all" below.

### care-management (M3) — `CareManagement.Contracts` (committed, #65)

| Event (`carebridge.care-management.…`) | v0.6 event | Consumers | Payload | Change from v0.6 |
|---|---|---|---|---|
| `case-opened` | `CaseCreated` | monitoring, coordination, all | `caseId`, `dischargedOn` (date), `openedAt` | Drops `PatientName`, `DiagnosisDescription` and `DiagnosisCode` (F10). No patient identifier: the case's `PatientRef` is an external record number, no consumer needs it (they work per case), and the BFF resolves the patient at read time; a pseudonymous `patientId?` can be added later (additive). The care pathway is `templateCode` on `care-plan-activated`, published in the same transaction. The status is always Open, and `case-status-changed` follows at once. |
| `case-status-changed` | `CaseUpdated` | monitoring, coordination, all | `caseId`, `status` (`CaseStatus`), `previousStatus`, `changedAt` | Renamed: the event only ever carried a status change. No closure outcome and no hold reason. |
| `care-plan-activated` | `CarePlanActivated` | monitoring, all | `carePlanId`, `caseId`, `templateCode`, `templateVersion`, `milestones[]` (`milestoneId`, `milestoneCode`, `kind` (`MilestoneKind`), `dueOn` (date)), `activatedAt` | `TemplateName` becomes `templateCode`. The milestone list with due dates replaces `MilestoneCount`, so monitoring can detect missed milestones from its own projection instead of polling (ADR-014, F9). Due dates are calendar dates. |
| `milestone-completed` | `MilestoneCompleted` | monitoring, notifications, all | `milestoneId`, `carePlanId`, `caseId`, `milestoneCode`, `source` (`MilestoneCompletionSource`), `completedAt`, `taskId?`, `appointmentId?` | `MilestoneName` becomes `milestoneCode`. `source` and the task or appointment id say what completed it. |
| `milestone-skipped` | — | monitoring, all | `milestoneId`, `carePlanId`, `caseId`, `milestoneCode`, `skippedAt` | New. The coordinator's reason stays in the context. |
| `milestone-missed` | — | monitoring, all | `milestoneId`, `carePlanId`, `caseId`, `milestoneCode`, `dueOn`, `missedAt` | New: care-management's milestone scheduler marks a due milestone missed after its grace period. Monitoring consumes it (#71) and raises one alert per milestone. |

Monitoring raises missed-milestone alerts from `milestone-missed` (#71) instead of running its own due-date scheduler
over a projection of `care-plan-activated`, as F9 first planned: care-management owns the plan and the grace period,
and the event carries all the alert needs. Monitoring consumes no other care-management event yet; the other rows list
it as a planned consumer, for a projection of the caseload or for resolving alerts on completion should a missed
milestone ever be completable late (see the [monitoring README](../../src/Contexts/Monitoring/README.md#missed-milestones)).

### monitoring (M4) — `Monitoring.Contracts` (observation-recorded committed, #69; the alert events, #72)

| Event (`carebridge.monitoring.…`) | v0.6 event | Consumers | Payload | Change from v0.6 |
|---|---|---|---|---|
| `observation-recorded` | `ObservationReceived` | all | `observationId`, `caseId`, `observationCode` (LOINC), `effectiveAt`, `recordedAt` | Drops `Value` and `Unit`: rule evaluation now runs inside monitoring (ADR-014), so no other context needs the reading. The type is the LOINC code of monitoring's observation catalog rather than an enum, so a new observation type is an additive change of the code set, not a breaking change of the contract. `effectiveAt` (when the reading was taken) is added next to `recordedAt` (when monitoring stored it): a device batch can arrive hours after the readings. |
| `alert-raised` | `AlertRaised` | coordination, notifications, all | `alertId`, `caseId`, `alertType` (`AlertType`: `threshold`, `trend`, `missedMilestone`), `severity` (`AlertSeverity`), `raisedAt`, `ruleCode?` (the rule id), `ruleVersion?`, `observationId?`, `milestoneId?` | `Title` and `Description` (free text) become `ruleCode` and `ruleVersion`, absent for a missed milestone, which has no rule. The untyped `SourceEventId` becomes `observationId` (the anchor reading) or `milestoneId`; the milestone id replaces v0.6's HTTP lookup (ADR-014). Published once per alert: a repeat or a duplicate hit publishes nothing. |
| `alert-acknowledged` | `AlertAcknowledged` | all | `alertId`, `caseId`, `alertType`, `severity`, `raisedAt`, `acknowledgedAt`, `ruleCode?`, `milestoneId?`, `escalatedAt?` | `AcknowledgedBy` (a name) is dropped rather than turned into a user id: the token's `sub` is not a GUID in every identity provider (the test personas' are strings), and a free-text subject fails the PHI guard. The user stays on the alert and in its audit columns; an `acknowledgedByUserId?` can be added later (additive). The type, severity and raise time let a consumer measure the time to acknowledge without a lookup. |
| `alert-resolved` | `AlertResolved` | all | `alertId`, `caseId`, `alertType`, `severity`, `raisedAt`, `resolvedAt`, `ruleCode?`, `milestoneId?`, `acknowledgedAt?`, `escalatedAt?` | `ResolvedBy` is dropped like `AcknowledgedBy`, and the resolution note (free text) never leaves monitoring. `acknowledgedAt` is absent when the alert was resolved directly from Open (a dismissal). |
| `alert-escalated` | — | notifications, all | `alertId`, `caseId`, `alertType`, `severity`, `raisedAt`, `escalatedAt`, `ruleCode?`, `milestoneId?` | New: an Open Critical alert nobody acknowledged within monitoring's SLA (`Monitoring:Alerts:CriticalAcknowledgementSla`, 15 minutes by default). Published at most once per alert. |

### coordination (M5) — `Coordination.Contracts`

`task-completed` and `appointment-completed` were committed first (#65, contracts-first): care-management consumed them
before the coordination context existed, so their schemas are fixed, and #77 and #78 publish these exact types. The task
events are committed (#77): `task-created`, `task-assigned`, `task-status-changed` and `task-completed`. A user is named
by `SubjectUserIds.FromSubject(sub)` (section 5's `<role>UserId`), which keeps a GUID subject and maps any other subject
to a name-based UUID, so `completedByUserId` and `assigneeUserId` never carry the subject string. The appointment
events are committed (#78): `appointment-booked`, `appointment-status-changed`, `appointment-completed` and
`appointment-missed`. They carry no user and no location: the appointment's location is free text and stays in
coordination.

| Event (`carebridge.coordination.…`) | v0.6 event | Consumers | Payload | Change from v0.6 |
|---|---|---|---|---|
| `task-created` | `TaskCreated` | all | `taskId`, `caseId`, `taskTypeCode` (`alert-follow-up`, `missed-milestone-follow-up`, `manual`), `priority` (`TaskPriority`), `dueAt`, `createdAt`, `alertId?`, `milestoneId?` | `Title` (free text) becomes `taskTypeCode`. Adds `milestoneId`, copied from the alert (ADR-014). `dueAt` is required: every task has an SLA due date. |
| `task-assigned` | — | notifications, all | `taskId`, `caseId`, `assigneeUserId`, `priority`, `dueAt`, `assignedAt`, `previousAssigneeUserId?` | New: an assignment, a reassignment, or a coordinator taking an unassigned task by starting it. The priority and due date let notifications tell the assignee without a lookup. |
| `task-status-changed` | `TaskUpdated` | all | `taskId`, `caseId`, `status` (`CareTaskStatus`), `previousStatus`, `changedAt` | Renamed like `case-status-changed`: one event per lifecycle move (start, complete, defer, reopen, cancel); a completion also publishes `task-completed`. No free text. |
| `task-completed` | `TaskCompleted` | care-management, all | `taskId`, `caseId`, `alertId?`, `milestoneId?`, `completedByUserId`, `completedAt` | `CompletedBy` (a name) becomes a user id. `milestoneId` lets care-management complete the milestone locally. |
| `appointment-booked` | `AppointmentBooked` | notifications, all | `appointmentId`, `caseId`, `appointmentType` (`AppointmentType`), `scheduledAt`, `durationMinutes`, `bookedAt`, `milestoneId?` | `Type` (a string) becomes an enum. Published when a proposed appointment is booked; a proposal publishes nothing. |
| `appointment-status-changed` | — | all | `appointmentId`, `caseId`, `status` (`AppointmentStatus`), `previousStatus`, `changedAt` | New, like `task-status-changed`: one event per lifecycle move (book, complete, cancel, mark no-show); a booking also publishes `appointment-booked`, a completion `appointment-completed`. |
| `appointment-completed` | `AppointmentCompleted` | care-management, all | `appointmentId`, `caseId`, `appointmentType`, `completedAt`, `milestoneId?` | Adds `appointmentType` and `milestoneId` so care-management can complete the linked milestone. |
| `appointment-missed` | `AppointmentMissed` | notifications (#269), all | `appointmentId`, `caseId`, `appointmentType`, `scheduledAt`, `missedAt`, `reasonCode` (`no-show`, `not-completed`), `milestoneId?` | Adds `appointmentType`, `milestoneId`, `missedAt` and `reasonCode`. v0.6 published it only for a manual no-show; v2 also publishes it from a scheduled check when a booked appointment is still not completed its grace period after the start (`Coordination:Appointments:MissedGracePeriod`, 4 hours by default). At most once per appointment, whichever comes first. The reason is a code, not an enum, so a new reason is additive. |

### notifications (M5) — `Notifications.Contracts` (notification-sent committed, #80)

| Event (`carebridge.notifications.…`) | v0.6 event | Consumers | Payload | Change from v0.6 |
|---|---|---|---|---|
| `notification-sent` | `NotificationSent` | all | `notificationId`, `channel` (`NotificationChannel`: `InApp`, `Email`), `recipientUserKey`, `templateCode`, `sentAt`, `caseId?`, `alertId?` | `Recipient` (an email address or phone number) becomes `recipientUserKey`; `Subject` (free text) becomes `templateCode`. The recipient is the token's `sub` of the routing directory (`synthetic-persona-cora` in the local realm), not a GUID, hence `…UserKey` rather than the planned `recipientUserId`. `alertId` names the alert the notification is about, and is absent for a missed appointment's notification (`templateCode` `appointment-missed`, #269). Published once per notification: when an in-app notification is stored and when the provider accepted an e-mail. |

### audit and insights (M6)

Both consume every event above (ADR-014). Insights publishes nothing and builds rebuildable projections. Audit's own
contract, `Audit.Contracts`, holds one event that the BFF publishes and only audit consumes (#85):

| Event (`carebridge.audit.…`) | v0.6 event | Producer | Consumers | Payload | Notes |
|---|---|---|---|---|---|
| `patient-record-accessed` | — | the BFF | audit | `caseId`, `accessedByUserId`, `routeKey`, `purposeCode` (`treatment`, `operations`, `unspecified`), `accessedAt` | New: a user read a patient's case through the BFF (a `2xx` `GET` of a case-scoped route), at most once per user and case in a five-minute window. `routeKey` is the route template (`/api/care-management/v1/cases/{caseId}`), never the URL as sent. Source `/carebridge/audit`: the contract is audit's, and the BFF, which may not reference a context's projects, keeps a copy that `tests/Bff.Tests` compares field by field. Not consumed by insights or pushed to browsers. Best-effort: the BFF has no outbox ([audit-log.md](audit-log.md), section 7). |

Audit (built, #84) reads every topic from its `audit` subscription: the AppHost names `audit` in every
`AddCareBridgeIntegrationEvent<T>`, and the audit API listens on the topic of every event type in the `*.Contracts`
assemblies it references (`AuditedEvents`, which a test keeps equal to the committed schemas in `contracts/events`). A
new event type therefore needs no change in the audit context beyond referencing a new context's Contracts project. It
stores one append-only record per event id: the CloudEvents type, version, source and `time`, the subject (the
`<subject>Id` field), the `caseId`, the acting user when the event names one (a `*ByUserId` field), the producer's
trace id and the event's JSON as the payload, linked by a SHA-256 hash chain
([audit-log.md](audit-log.md)). An event without an id or a subject is dead-lettered. The audit record of an event is
therefore exactly as PHI-free as the event's contract.

Insights (#86) consumes the twenty context events above (not the access event) through its subscription `insights`. It keeps each one once, keyed by
the event id, in its own append-only event archive (the payload as published, with its type and version), and rebuilds
its projections by replaying that archive, so a contract version it consumes must stay deserializable for as long as
the archive holds events of it ([insights README](../../src/Contexts/Insights/README.md#event-archive-and-rebuild)).

### Enums

Each enum lives in the producing context's Contracts project and is versioned with the events that use it (adding a
value is a breaking change, section 3). Committed: `CaseStatus` (Open, Active, OnHold, Closed, Readmitted),
`MilestoneKind` (PhoneCall, Appointment, MedicationReview, Education, SelfMonitoring, Other) and
`MilestoneCompletionSource` (Manual, Task, Appointment) in care-management, and `AppointmentType` (FollowUp, LabWork,
Specialist), `TaskPriority` (Low, Medium, High, Urgent), `CareTaskStatus` (Open, InProgress, Completed, Deferred,
Canceled) and `AppointmentStatus` (Proposed, Booked, Completed, Canceled, NoShow) in coordination. The starting values of the others are the v0.6 ones: `ObservationType` (BloodPressure,
HeartRate, SpO2, Glucose, Temperature, Weight), `AlertType` (AbnormalReading, MissedMilestone), `Severity`
(Informational, Medium, High, Critical) and `NotificationChannel` (Email,
InApp, SMS).

## 8. Retired contracts

| Type and version | Replaced by | Retired on | PR |
|---|---|---|---|
| — | | | |

## 9. References

- CloudEvents 1.0.2 specification and the distributed tracing extension: <https://github.com/cloudevents/spec/tree/v1.0.2/cloudevents>
- W3C Trace Context (`traceparent`): <https://www.w3.org/TR/trace-context/>
- `JsonSchemaExporter`: <https://learn.microsoft.com/dotnet/standard/serialization/system-text-json/extract-schema>
- HIPAA de-identification (the 18 Safe Harbor identifiers), for the forbidden field list: <https://www.hhs.gov/hipaa/for-professionals/privacy/special-topics/de-identification/index.html>
- Code: `src/BuildingBlocks/CareBridge.BuildingBlocks.Contracts`, `tests/Contracts.Tests`, `tests/Contracts.Fixtures`, `contracts/events`
