# API and Event Contracts

**Document type:** Contract reference
**Status:** Living document. The [event catalog](#event-catalog) and the [event payloads](#event-payloads) are
generated from the committed contracts; the rest is written by hand.
**Last updated:** 2026-12-06

The two kinds of contract between CareBridge's deployables: the HTTP APIs that the BFF calls on the SPA's behalf, and
the integration events that the contexts exchange through Azure Service Bus. No context calls another context's API
([ADR-014](../decisions/014-right-sized-service-decomposition.md), communication rule 1): the HTTP contracts have one
client, the SPA through the BFF (and the device simulator, which posts readings to monitoring); the events are the only
way contexts talk to each other. Each context's endpoints are listed in the [service catalog](service-catalog.md). The
v0.6 version of this page is [archived](../archive/v0.6/architecture/api-and-event-contracts.md).

---

## HTTP APIs

The rules every context API follows, and the building block that implements them
(`src/BuildingBlocks/CareBridge.BuildingBlocks.Api`), are in the developer guide
[API conventions](../developer/api-conventions.md). In short:

| Concern | Rule | Guide |
|---|---|---|
| Versioning | URL version route groups, `/api/v1/...`; a breaking change is a new `/api/v2` group and OpenAPI document next to v1 | [§3](../developer/api-conventions.md#3-versioning-apivn-route-groups) |
| Routes | Resources and their custom methods, `POST /api/v1/alerts/{id}:acknowledge` (AIP-136), never a `PATCH` of a status | [§2](../developer/api-conventions.md#2-endpoint-groups-and-vertical-slices) |
| Errors | RFC 9457 problem details: `400` validation with `errors`, `404`, `409` for a transition the state machine refuses, `412`/`428` for `If-Match`, `422` for a reused `Idempotency-Key`, `500` with a trace id; `503` with `Retry-After` while the database is unreachable | [§5](../developer/api-conventions.md#5-problemdetails-for-every-error) |
| Concurrency | Every command on an existing resource requires `If-Match` with the resource's `ETag` (PostgreSQL's `xmin`) | [§9](../developer/api-conventions.md#9-entity-tags-and-if-match) |
| Retries | Creates take an `Idempotency-Key` (optional for intake, required by the observation, task and appointment creates); a repeat replays the first response | [§8](../developer/api-conventions.md#8-idempotency-key) |
| Lists | Cursor pagination with an opaque, protected cursor; `pageSize + 1` rows read to detect a next page | [§7](../developer/api-conventions.md#7-cursor-pagination) |
| JSON | camelCase properties, enums as camelCase names (`onHold`), UTC instants | [§6](../developer/api-conventions.md#6-openapi-and-scalar) |
| Authorization | A token for the context's audience and exactly one permission per endpoint | [security guide](../developer/security.md) |

**OpenAPI.** Each context API's OpenAPI 3.1 document is generated at build time into `artifacts/openapi/` and committed
as `contracts/openapi/<context>.v1.json`. Each context's `OpenApiSnapshotTests` fails when the API and the committed
document differ, and the SPA generates its typed clients from the committed documents (`pnpm api:generate`,
[`src/Frontend/openapi.config.ts`](../../src/Frontend/openapi.config.ts); `pnpm api:check` in CI). Through the BFF a
context's `/api/v1/...` is `/api/<context>/v1/...`, and a `Location` header is rewritten to match
([BFF README](../../src/Bff/CareBridge.Bff/README.md#csrf-redirects-and-headers)).

### FHIR R4 facade

Care-management also accepts a discharge as FHIR R4 ([ADR-022](../decisions/022-fhir-r4-facade-with-the-firely-sdk.md),
[#114](https://github.com/artemsemdev/CareBridge/issues/114)), and care-management, coordination and monitoring export
their data as read-only R4 resources ([#115](https://github.com/artemsemdev/CareBridge/issues/115)). The contract is
FHIR's, not the OpenAPI document's:

| Endpoint | Permission | Contract |
|---|---|---|
| `GET /fhir/r4/metadata` | `cases.read` | The CapabilityStatement of the whole base (FHIR 4.0.1, JSON): the `transaction` interaction, what is read from Patient, Encounter and Condition, and the read and search of each exported type. Served by care-management. Pinned by `tests/CareManagement.Api.Tests/Fhir/Snapshots/CapabilityStatement.verified.json`. |
| `POST /fhir/r4`, `POST /fhir/r4/Bundle` | `cases.write` | A `transaction` Bundle of one Patient, one finished Encounter and one or more Conditions, `application/fhir+json`; `200` with a `transaction-response` Bundle. Diagnoses must be in the ICD-10-CM value set `https://carebridge.example/fhir/ValueSet/discharge-diagnoses`. |
| `GET /fhir/r4/CarePlan/{id}`, `GET /fhir/r4/CarePlan?patient:identifier=...` | `careplans.read` | care-management: a case's care plan, each milestone an `activity`. |
| `GET /fhir/r4/Task/{id}`, `GET /fhir/r4/Task?patient:identifier=...` | `coordination.read` | coordination: a task. |
| `GET /fhir/r4/Observation/{id}`, `GET /fhir/r4/Observation?patient:identifier=...` | `observations.read` | monitoring: a reading, LOINC-coded, its value a UCUM `valueQuantity`. |

An exported resource names its patient as the patient of a case: the logical reference
`{"type": "Patient", "identifier": {"system": "https://carebridge.example/fhir/sid/case", "value": "<case id>"}}`.
A search takes exactly that identifier once, `patient:identifier=https://carebridge.example/fhir/sid/case|<case id>`,
and optionally `_count` (1 to 100, default 25), the `cursor` of a `next` link and `_format=json`; it returns a
`searchset` Bundle whose `next` link carries the REST API's opaque cursor. Links and `fullUrl`s are relative to the
server root (`/fhir/r4/...`). Each export maps what the REST read of the same data returns, under the same permission.

Errors are `OperationOutcome`s: `400` for a body that is not valid R4 or not a Bundle, or a search the facade does not
support (any other parameter is refused, never ignored), `404` for an id that names nothing, `413` above 1 MiB, `415`
for another media type, `422` for a Bundle that breaks an intake rule, `409` for a domain conflict. The facade runs the REST
intake's use case, so a FHIR intake publishes the same integration events as `POST /api/v1/cases`; the event contracts
do not change. The browser reaches the facade through the BFF at the same path (`/fhir/r4/...`,
[FHIR routes](../../src/Bff/CareBridge.Bff/README.md#fhir-routes)). Synthetic sample Bundles are in
[`samples/fhir`](../../samples/fhir/README.md); the rules are in the
[care-management README](../../src/Contexts/CareManagement/README.md#fhir-r4-facade), and each export's mapping in
its context's README ([CarePlan](../../src/Contexts/CareManagement/README.md#fhir-export-careplan),
[Task](../../src/Contexts/Coordination/README.md#fhir-export-task),
[Observation](../../src/Contexts/Monitoring/README.md#fhir-export-observation)).

---

## Integration events

The rules every event follows are in the [event contract policy](event-contract-policy.md); how a context publishes and
consumes them is in the developer guide [messaging](../developer/messaging.md). In short:

| Concern | Rule | Where |
|---|---|---|
| Identity | CloudEvents type `carebridge.<context>.<event>` and an integer version on the C# record (`[IntegrationEvent("...", version: 1)]`) in the producer's `<Context>.Contracts` project, the only project another context may reference | [policy §2, §5](event-contract-policy.md#2-envelope) |
| Topology | One Service Bus topic per type and version (`<type>.v<version>`), one subscription per consuming context, named after it, declared in the AppHost and rendered into the emulator's configuration and the Bicep; services never create entities | [messaging §5](../developer/messaging.md#5-topology) |
| Delivery | Transactional outbox in the producer's database, durable inbox keyed by message id in the consumer's; at least once, de-duplicated | [messaging §6](../developer/messaging.md#6-storage-outbox-and-inbox) |
| Wire format | JSON body, CloudEvents attributes as application properties, the W3C `traceparent` in `parent-id` | [messaging §9](../developer/messaging.md#9-wire-format-scheduling-and-tracing) |
| Versioning | Within a version only additive changes; a breaking change is a new type version on a new topic. `tests/Contracts.Tests` compares every schema with the committed one in `contracts/events` | [policy §3](event-contract-policy.md#3-versioning) |
| PHI | Identifiers, codes, statuses and instants only: no names, free text, readings or contact details. `tests/Contracts.Tests` rejects a field that could carry PHI | [policy §4](event-contract-policy.md#4-phi-policy) |
| Failures | Retried in process, then dead-lettered into the consumer's `wolverine_dead_letters` table; a malformed payload is dead-lettered at once | [messaging §7–8](../developer/messaging.md#7-error-policy) |

Two subscribers are not contexts: the BFF reads its own subscription `bff` on the alert, task and notification topics
with plain Service Bus processors and no inbox, to push live updates to browsers
([ADR-020](../decisions/020-live-updates-signalr-in-the-bff.md)); and audit's `patient-record-accessed` is published by
the BFF, from an in-memory queue without an outbox ([audit log §7](audit-log.md)).

### Event catalog

Every topic, the process that publishes it and the subscriptions the AppHost declares on it. The contract column links
the committed JSON Schema; which v0.6 event each one replaces is in the
[policy, section 7](event-contract-policy.md#7-v2-event-catalog-and-its-v06-lineage).

<!-- BEGIN GENERATED: event-catalog -->
<!-- Generated by scripts/docs/generate-contract-docs.py from contracts/ and the AppHost; do not edit. -->

| Topic (event type and version) | Contract | Published by | Subscriptions |
|---|---|---|---|
| `carebridge.care-management.care-plan-activated.v1` | [care-management](../../contracts/events/carebridge.care-management.care-plan-activated.v1.schema.json) | care-management | `audit`, `insights` |
| `carebridge.care-management.case-opened.v1` | [care-management](../../contracts/events/carebridge.care-management.case-opened.v1.schema.json) | care-management | `audit`, `insights` |
| `carebridge.care-management.case-status-changed.v1` | [care-management](../../contracts/events/carebridge.care-management.case-status-changed.v1.schema.json) | care-management | `audit`, `insights` |
| `carebridge.care-management.milestone-completed.v1` | [care-management](../../contracts/events/carebridge.care-management.milestone-completed.v1.schema.json) | care-management | `audit`, `insights` |
| `carebridge.care-management.milestone-missed.v1` | [care-management](../../contracts/events/carebridge.care-management.milestone-missed.v1.schema.json) | care-management | `monitoring`, `audit`, `insights` |
| `carebridge.care-management.milestone-skipped.v1` | [care-management](../../contracts/events/carebridge.care-management.milestone-skipped.v1.schema.json) | care-management | `audit`, `insights` |
| `carebridge.monitoring.alert-acknowledged.v1` | [monitoring](../../contracts/events/carebridge.monitoring.alert-acknowledged.v1.schema.json) | monitoring | `audit`, `bff`, `insights` |
| `carebridge.monitoring.alert-escalated.v1` | [monitoring](../../contracts/events/carebridge.monitoring.alert-escalated.v1.schema.json) | monitoring | `notifications`, `audit`, `bff`, `insights` |
| `carebridge.monitoring.alert-raised.v1` | [monitoring](../../contracts/events/carebridge.monitoring.alert-raised.v1.schema.json) | monitoring | `audit`, `coordination`, `notifications`, `bff`, `insights` |
| `carebridge.monitoring.alert-resolved.v1` | [monitoring](../../contracts/events/carebridge.monitoring.alert-resolved.v1.schema.json) | monitoring | `audit`, `bff`, `insights` |
| `carebridge.monitoring.observation-recorded.v1` | [monitoring](../../contracts/events/carebridge.monitoring.observation-recorded.v1.schema.json) | monitoring | `audit`, `insights` |
| `carebridge.coordination.appointment-booked.v1` | [coordination](../../contracts/events/carebridge.coordination.appointment-booked.v1.schema.json) | coordination | `audit`, `insights` |
| `carebridge.coordination.appointment-completed.v1` | [coordination](../../contracts/events/carebridge.coordination.appointment-completed.v1.schema.json) | coordination | `care-management`, `audit`, `insights` |
| `carebridge.coordination.appointment-missed.v1` | [coordination](../../contracts/events/carebridge.coordination.appointment-missed.v1.schema.json) | coordination | `audit`, `notifications`, `insights` |
| `carebridge.coordination.appointment-status-changed.v1` | [coordination](../../contracts/events/carebridge.coordination.appointment-status-changed.v1.schema.json) | coordination | `audit`, `insights` |
| `carebridge.coordination.task-assigned.v1` | [coordination](../../contracts/events/carebridge.coordination.task-assigned.v1.schema.json) | coordination | `audit`, `bff`, `insights` |
| `carebridge.coordination.task-completed.v1` | [coordination](../../contracts/events/carebridge.coordination.task-completed.v1.schema.json) | coordination | `care-management`, `audit`, `insights` |
| `carebridge.coordination.task-created.v1` | [coordination](../../contracts/events/carebridge.coordination.task-created.v1.schema.json) | coordination | `audit`, `bff`, `insights` |
| `carebridge.coordination.task-status-changed.v1` | [coordination](../../contracts/events/carebridge.coordination.task-status-changed.v1.schema.json) | coordination | `audit`, `bff`, `insights` |
| `carebridge.notifications.notification-sent.v1` | [notifications](../../contracts/events/carebridge.notifications.notification-sent.v1.schema.json) | notifications | `audit`, `bff`, `insights` |
| `carebridge.audit.patient-record-accessed.v1` | [audit](../../contracts/events/carebridge.audit.patient-record-accessed.v1.schema.json) | bff | `audit` |

<!-- END GENERATED: event-catalog -->

### Event payloads

The `data` of each event, from its committed schema. Instants are UTC (`date-time`), dates are calendar dates (`date`),
and enums travel as their names.

<!-- BEGIN GENERATED: event-payloads -->
<!-- Generated by scripts/docs/generate-contract-docs.py from contracts/ and the AppHost; do not edit. -->

#### `carebridge.care-management.care-plan-activated.v1`

Published by care-management; subscriptions `audit`, `insights`. Schema: [`carebridge.care-management.care-plan-activated.v1.schema.json`](../../contracts/events/carebridge.care-management.care-plan-activated.v1.schema.json).

| Field | Type | Required |
|---|---|---|
| `carePlanId` | uuid | yes |
| `caseId` | uuid | yes |
| `templateCode` | string | yes |
| `templateVersion` | integer | yes |
| `milestones` | array of objects (`milestoneId` uuid, `milestoneCode` string, `kind` enum: `PhoneCall`, `Appointment`, `MedicationReview`, `Education`, `SelfMonitoring`, `Other`, `dueOn` date) | yes |
| `activatedAt` | date-time | yes |

#### `carebridge.care-management.case-opened.v1`

Published by care-management; subscriptions `audit`, `insights`. Schema: [`carebridge.care-management.case-opened.v1.schema.json`](../../contracts/events/carebridge.care-management.case-opened.v1.schema.json).

| Field | Type | Required |
|---|---|---|
| `caseId` | uuid | yes |
| `dischargedOn` | date | yes |
| `openedAt` | date-time | yes |

#### `carebridge.care-management.case-status-changed.v1`

Published by care-management; subscriptions `audit`, `insights`. Schema: [`carebridge.care-management.case-status-changed.v1.schema.json`](../../contracts/events/carebridge.care-management.case-status-changed.v1.schema.json).

| Field | Type | Required |
|---|---|---|
| `caseId` | uuid | yes |
| `status` | enum: `Open`, `Active`, `OnHold`, `Closed`, `Readmitted` | yes |
| `previousStatus` | enum: `Open`, `Active`, `OnHold`, `Closed`, `Readmitted` | yes |
| `changedAt` | date-time | yes |

#### `carebridge.care-management.milestone-completed.v1`

Published by care-management; subscriptions `audit`, `insights`. Schema: [`carebridge.care-management.milestone-completed.v1.schema.json`](../../contracts/events/carebridge.care-management.milestone-completed.v1.schema.json).

| Field | Type | Required |
|---|---|---|
| `milestoneId` | uuid | yes |
| `carePlanId` | uuid | yes |
| `caseId` | uuid | yes |
| `milestoneCode` | string | yes |
| `source` | enum: `Manual`, `Task`, `Appointment` | yes |
| `completedAt` | date-time | yes |
| `taskId` | uuid or null | no |
| `appointmentId` | uuid or null | no |

#### `carebridge.care-management.milestone-missed.v1`

Published by care-management; subscriptions `monitoring`, `audit`, `insights`. Schema: [`carebridge.care-management.milestone-missed.v1.schema.json`](../../contracts/events/carebridge.care-management.milestone-missed.v1.schema.json).

| Field | Type | Required |
|---|---|---|
| `milestoneId` | uuid | yes |
| `carePlanId` | uuid | yes |
| `caseId` | uuid | yes |
| `milestoneCode` | string | yes |
| `dueOn` | date | yes |
| `missedAt` | date-time | yes |

#### `carebridge.care-management.milestone-skipped.v1`

Published by care-management; subscriptions `audit`, `insights`. Schema: [`carebridge.care-management.milestone-skipped.v1.schema.json`](../../contracts/events/carebridge.care-management.milestone-skipped.v1.schema.json).

| Field | Type | Required |
|---|---|---|
| `milestoneId` | uuid | yes |
| `carePlanId` | uuid | yes |
| `caseId` | uuid | yes |
| `milestoneCode` | string | yes |
| `skippedAt` | date-time | yes |

#### `carebridge.monitoring.alert-acknowledged.v1`

Published by monitoring; subscriptions `audit`, `bff`, `insights`. Schema: [`carebridge.monitoring.alert-acknowledged.v1.schema.json`](../../contracts/events/carebridge.monitoring.alert-acknowledged.v1.schema.json).

| Field | Type | Required |
|---|---|---|
| `alertId` | uuid | yes |
| `caseId` | uuid | yes |
| `alertType` | enum: `Threshold`, `Trend`, `MissedMilestone` | yes |
| `severity` | enum: `Low`, `Medium`, `High`, `Critical` | yes |
| `raisedAt` | date-time | yes |
| `acknowledgedAt` | date-time | yes |
| `ruleCode` | string or null | no |
| `milestoneId` | uuid or null | no |
| `escalatedAt` | date-time or null | no |

#### `carebridge.monitoring.alert-escalated.v1`

Published by monitoring; subscriptions `notifications`, `audit`, `bff`, `insights`. Schema: [`carebridge.monitoring.alert-escalated.v1.schema.json`](../../contracts/events/carebridge.monitoring.alert-escalated.v1.schema.json).

| Field | Type | Required |
|---|---|---|
| `alertId` | uuid | yes |
| `caseId` | uuid | yes |
| `alertType` | enum: `Threshold`, `Trend`, `MissedMilestone` | yes |
| `severity` | enum: `Low`, `Medium`, `High`, `Critical` | yes |
| `raisedAt` | date-time | yes |
| `escalatedAt` | date-time | yes |
| `ruleCode` | string or null | no |
| `milestoneId` | uuid or null | no |

#### `carebridge.monitoring.alert-raised.v1`

Published by monitoring; subscriptions `audit`, `coordination`, `notifications`, `bff`, `insights`. Schema: [`carebridge.monitoring.alert-raised.v1.schema.json`](../../contracts/events/carebridge.monitoring.alert-raised.v1.schema.json).

| Field | Type | Required |
|---|---|---|
| `alertId` | uuid | yes |
| `caseId` | uuid | yes |
| `alertType` | enum: `Threshold`, `Trend`, `MissedMilestone` | yes |
| `severity` | enum: `Low`, `Medium`, `High`, `Critical` | yes |
| `raisedAt` | date-time | yes |
| `ruleCode` | string or null | no |
| `ruleVersion` | integer or null | no |
| `observationId` | uuid or null | no |
| `milestoneId` | uuid or null | no |
| `effectiveAt` | date-time or null | no |

#### `carebridge.monitoring.alert-resolved.v1`

Published by monitoring; subscriptions `audit`, `bff`, `insights`. Schema: [`carebridge.monitoring.alert-resolved.v1.schema.json`](../../contracts/events/carebridge.monitoring.alert-resolved.v1.schema.json).

| Field | Type | Required |
|---|---|---|
| `alertId` | uuid | yes |
| `caseId` | uuid | yes |
| `alertType` | enum: `Threshold`, `Trend`, `MissedMilestone` | yes |
| `severity` | enum: `Low`, `Medium`, `High`, `Critical` | yes |
| `raisedAt` | date-time | yes |
| `resolvedAt` | date-time | yes |
| `ruleCode` | string or null | no |
| `milestoneId` | uuid or null | no |
| `acknowledgedAt` | date-time or null | no |
| `escalatedAt` | date-time or null | no |

#### `carebridge.monitoring.observation-recorded.v1`

Published by monitoring; subscriptions `audit`, `insights`. Schema: [`carebridge.monitoring.observation-recorded.v1.schema.json`](../../contracts/events/carebridge.monitoring.observation-recorded.v1.schema.json).

| Field | Type | Required |
|---|---|---|
| `observationId` | uuid | yes |
| `caseId` | uuid | yes |
| `observationCode` | string | yes |
| `effectiveAt` | date-time | yes |
| `recordedAt` | date-time | yes |

#### `carebridge.coordination.appointment-booked.v1`

Published by coordination; subscriptions `audit`, `insights`. Schema: [`carebridge.coordination.appointment-booked.v1.schema.json`](../../contracts/events/carebridge.coordination.appointment-booked.v1.schema.json).

| Field | Type | Required |
|---|---|---|
| `appointmentId` | uuid | yes |
| `caseId` | uuid | yes |
| `appointmentType` | enum: `FollowUp`, `LabWork`, `Specialist` | yes |
| `scheduledAt` | date-time | yes |
| `durationMinutes` | integer | yes |
| `bookedAt` | date-time | yes |
| `milestoneId` | uuid or null | no |

#### `carebridge.coordination.appointment-completed.v1`

Published by coordination; subscriptions `care-management`, `audit`, `insights`. Schema: [`carebridge.coordination.appointment-completed.v1.schema.json`](../../contracts/events/carebridge.coordination.appointment-completed.v1.schema.json).

| Field | Type | Required |
|---|---|---|
| `appointmentId` | uuid | yes |
| `caseId` | uuid | yes |
| `appointmentType` | enum: `FollowUp`, `LabWork`, `Specialist` | yes |
| `completedAt` | date-time | yes |
| `milestoneId` | uuid or null | no |

#### `carebridge.coordination.appointment-missed.v1`

Published by coordination; subscriptions `audit`, `notifications`, `insights`. Schema: [`carebridge.coordination.appointment-missed.v1.schema.json`](../../contracts/events/carebridge.coordination.appointment-missed.v1.schema.json).

| Field | Type | Required |
|---|---|---|
| `appointmentId` | uuid | yes |
| `caseId` | uuid | yes |
| `appointmentType` | enum: `FollowUp`, `LabWork`, `Specialist` | yes |
| `scheduledAt` | date-time | yes |
| `missedAt` | date-time | yes |
| `reasonCode` | string | yes |
| `milestoneId` | uuid or null | no |

#### `carebridge.coordination.appointment-status-changed.v1`

Published by coordination; subscriptions `audit`, `insights`. Schema: [`carebridge.coordination.appointment-status-changed.v1.schema.json`](../../contracts/events/carebridge.coordination.appointment-status-changed.v1.schema.json).

| Field | Type | Required |
|---|---|---|
| `appointmentId` | uuid | yes |
| `caseId` | uuid | yes |
| `status` | enum: `Proposed`, `Booked`, `Completed`, `Canceled`, `NoShow` | yes |
| `previousStatus` | enum: `Proposed`, `Booked`, `Completed`, `Canceled`, `NoShow` | yes |
| `changedAt` | date-time | yes |

#### `carebridge.coordination.task-assigned.v1`

Published by coordination; subscriptions `audit`, `bff`, `insights`. Schema: [`carebridge.coordination.task-assigned.v1.schema.json`](../../contracts/events/carebridge.coordination.task-assigned.v1.schema.json).

| Field | Type | Required |
|---|---|---|
| `taskId` | uuid | yes |
| `caseId` | uuid | yes |
| `assigneeUserId` | uuid | yes |
| `priority` | enum: `Low`, `Medium`, `High`, `Urgent` | yes |
| `dueAt` | date-time | yes |
| `assignedAt` | date-time | yes |
| `previousAssigneeUserId` | uuid or null | no |

#### `carebridge.coordination.task-completed.v1`

Published by coordination; subscriptions `care-management`, `audit`, `insights`. Schema: [`carebridge.coordination.task-completed.v1.schema.json`](../../contracts/events/carebridge.coordination.task-completed.v1.schema.json).

| Field | Type | Required |
|---|---|---|
| `taskId` | uuid | yes |
| `caseId` | uuid | yes |
| `completedByUserId` | uuid | yes |
| `completedAt` | date-time | yes |
| `alertId` | uuid or null | no |
| `milestoneId` | uuid or null | no |

#### `carebridge.coordination.task-created.v1`

Published by coordination; subscriptions `audit`, `bff`, `insights`. Schema: [`carebridge.coordination.task-created.v1.schema.json`](../../contracts/events/carebridge.coordination.task-created.v1.schema.json).

| Field | Type | Required |
|---|---|---|
| `taskId` | uuid | yes |
| `caseId` | uuid | yes |
| `taskTypeCode` | string | yes |
| `priority` | enum: `Low`, `Medium`, `High`, `Urgent` | yes |
| `dueAt` | date-time | yes |
| `createdAt` | date-time | yes |
| `alertId` | uuid or null | no |
| `milestoneId` | uuid or null | no |

#### `carebridge.coordination.task-status-changed.v1`

Published by coordination; subscriptions `audit`, `bff`, `insights`. Schema: [`carebridge.coordination.task-status-changed.v1.schema.json`](../../contracts/events/carebridge.coordination.task-status-changed.v1.schema.json).

| Field | Type | Required |
|---|---|---|
| `taskId` | uuid | yes |
| `caseId` | uuid | yes |
| `status` | enum: `Open`, `InProgress`, `Completed`, `Deferred`, `Canceled` | yes |
| `previousStatus` | enum: `Open`, `InProgress`, `Completed`, `Deferred`, `Canceled` | yes |
| `changedAt` | date-time | yes |

#### `carebridge.notifications.notification-sent.v1`

Published by notifications; subscriptions `audit`, `bff`, `insights`. Schema: [`carebridge.notifications.notification-sent.v1.schema.json`](../../contracts/events/carebridge.notifications.notification-sent.v1.schema.json).

| Field | Type | Required |
|---|---|---|
| `notificationId` | uuid | yes |
| `channel` | enum: `InApp`, `Email` | yes |
| `recipientUserKey` | string | yes |
| `templateCode` | string | yes |
| `sentAt` | date-time | yes |
| `caseId` | uuid or null | no |
| `alertId` | uuid or null | no |

#### `carebridge.audit.patient-record-accessed.v1`

Published by bff; subscriptions `audit`. Schema: [`carebridge.audit.patient-record-accessed.v1.schema.json`](../../contracts/events/carebridge.audit.patient-record-accessed.v1.schema.json).

| Field | Type | Required |
|---|---|---|
| `caseId` | uuid | yes |
| `accessedByUserId` | uuid | yes |
| `routeKey` | string | yes |
| `purposeCode` | string | yes |
| `accessedAt` | date-time | yes |

<!-- END GENERATED: event-payloads -->
