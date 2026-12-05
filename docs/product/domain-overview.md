# Domain Overview

**Document type:** Domain reference
**Last updated:** 2026-12-05

The domain CareBridge v2 implements, in the words the code uses. Which context owns each concept, and how they talk, is
in the [architecture documents](../architecture/README.md); the state machines are in each context's README.

---

## The Post-Discharge Care Problem

The 30 days following hospital discharge are among the most dangerous in a patient's care journey. During this window, patients face compounding risks: missed or incorrect medications, delayed follow-up appointments, undetected deterioration in vital signs, and gaps in communication between the hospital team and outpatient providers. These failures contribute directly to preventable hospital readmissions, adverse events, and higher costs for both patients and healthcare organizations.

Structured post-discharge care coordination — timely outreach, remote monitoring, milestone tracking, and proactive escalation — has been shown to materially reduce readmission risk. The challenge is operational: most provider organizations lack a unified system to orchestrate these activities across patients, staff, and time windows.

CareBridge addresses this gap as a reference implementation using synthetic data only ([ADR-010](../decisions/010-synthetic-data-only.md)).

---

## CareBridge Domain Focus

CareBridge covers a **narrow, well-defined operational scope**: the workflow from a patient's discharge through the
follow-up of their care plan.

A case starts when a care coordinator takes a discharged patient in (intake) and ends when it is closed or the patient
is readmitted. Everything inside this window — case tracking, care plan execution, observation intake, alerting, task
management, appointment coordination, notifications, the audit trail and the operational dashboard — is CareBridge's
domain.

### What CareBridge is not

| Not this | Why |
|---|---|
| An EHR (Electronic Health Record) | CareBridge does not manage the clinical record of truth. A case holds an opaque patient reference, the primary diagnosis code and the discharge date, entered at intake. |
| A billing or claims system | No reimbursement, coding, or financial workflows. |
| A patient portal | The users are internal operational staff: the four personas of [ADR-018 §4](../decisions/018-identity-oidc-bff.md) (care coordinator, clinician, operations manager, compliance auditor), not patients. |
| A medical device or diagnostic tool | CareBridge ingests readings and grades them with configured rules. It does not generate clinical diagnoses or treatment recommendations. |
| A general-purpose scheduling system | Appointments are post-discharge follow-ups of a case only. |

CareBridge is a **coordination layer**. It connects the dots between discharge, monitoring, outreach, and follow-up — surfacing risk and driving action for operational teams.

---

## Key Domain Concepts

| Concept | Owner | Definition |
|---|---|---|
| **Case** | care-management | The primary operational unit: one patient's post-discharge follow-up, opened at intake with a patient reference, a primary diagnosis (ICD-10) and a discharge date. Every observation, alert, task, appointment and notification names its case. Statuses: `Open`, `Active`, `OnHold`, `Closed` (with an outcome), `Readmitted`. Intake opens the case and activates its plan in one step, so a new case is `Active`. |
| **Care Plan** | care-management | The milestones of one care-plan template version for one case. The template is chosen from the primary diagnosis (`heart-failure`, `copd`, `post-surgical`, else `general`) and is data, not code. Statuses: `Draft`, `Active`, `Completed`, `Canceled` (when its case is closed or readmitted). |
| **Milestone** | care-management | A checkpoint of a care plan with a due date (discharge date plus the template's offset) and a kind (`PhoneCall`, `Appointment`, `MedicationReview`, `Education`, `SelfMonitoring`, `Other`). Statuses: `Pending`, `Due` (from its due date), `Missed` (past a grace period, by the milestone scheduler), `Completed` (by a coordinator, a task or an appointment), `Skipped` (with a reason). |
| **Observation** | monitoring | A reading for a case, recorded by a member of the care team or sent by a (simulated) home device: heart rate, systolic and diastolic blood pressure, oxygen saturation, body weight, blood glucose or body temperature, each a LOINC code with a fixed unit and range. The [observation reference](../domain/observation-reference.md) lists the types: LOINC codes, UCUM units, plausible ranges and alert thresholds. |
| **Alert** | monitoring | Something about a case that needs a person: a reading a threshold rule graded abnormal (`Threshold`), a weight-gain trend (`Trend`) or a missed milestone (`MissedMilestone`). Severities: `Low`, `Medium`, `High`, `Critical`. Statuses: `Open`, `Acknowledged`, `Resolved` (with a note; dismissing is resolving from `Open`). An unacknowledged `Critical` alert is escalated after its SLA. |
| **Task** | coordination | A work item for a care coordinator: created from every raised alert (`AlertFollowUp`, `MissedMilestoneFollowUp`) or by a coordinator (`Manual`), with a priority (`Low`, `Medium`, `High`, `Urgent`), an SLA due time and an assignee. Statuses: `Open`, `InProgress`, `Deferred`, `Completed`, `Canceled`. Completing a task linked to a milestone completes the milestone. |
| **Appointment** | coordination | A follow-up visit of a case (`followUp`, `labWork`, `specialist`). Statuses: `Proposed`, `Booked`, `Completed`, `Canceled`, `NoShow`. Completing it can complete a milestone; a booked appointment that is not completed in time, or a no-show, is reported missed once. |
| **Notification** | notifications | A message to a staff member about a raised or escalated alert or a missed appointment, routed by configured rules to roles, on the `InApp` channel (the user's inbox, pushed live) and, for some rules, `Email`. |
| **Audit record** | audit | An append-only, hash-chained record of every integration event and of every read of a patient's case through the BFF: what happened, to which case, by whom and when. |
| **Read model** | insights | The dashboard's key figures, the case timeline, alerts per day, task SLA compliance and the workload per coordinator, projected from the events. |

---

## Domain Boundaries

### Inside CareBridge (owned)

- Case lifecycle management (care-management)
- Care plan template instantiation and milestone tracking (care-management)
- Observation ingestion, validation, and rule evaluation (monitoring)
- Alert raising, de-duplication, triage and escalation (monitoring)
- Task creation, assignment, and lifecycle (coordination)
- Appointment coordination and missed-appointment detection (coordination)
- Notification routing, templating, delivery, and the in-app inbox (notifications)
- The tamper-evident audit trail (audit)
- Dashboard and timeline read models (insights)
- The Backend-for-Frontend that serves the web UI (BFF)

### External to CareBridge (integrated but not owned)

| External System | Relationship to CareBridge |
|---|---|
| **EHR / Hospital System** | Not integrated. Discharge data is entered at intake by a care coordinator; CareBridge never writes back. |
| **Patient Identity Source** | CareBridge stores only an opaque patient reference (`PT-0001`), never demographics. |
| **Device / RPM Vendors** | Simulated: the device simulator (`tools/DeviceSimulator`) posts readings to monitoring's batch API with its own client credentials. |
| **Identity provider** | Keycloak locally, Microsoft Entra External ID in the Azure templates ([ADR-018](../decisions/018-identity-oidc-bff.md)). CareBridge delegates authentication and owns authorization (roles to permissions). |
| **E-mail** | Mailpit locally, Azure Communication Services in the Azure templates. |
| **Azure Infrastructure** | The Azure templates in `infra/azure` (generated, never deployed by this project) run each context in Azure Container Apps on PostgreSQL Flexible Server and Service Bus ([ADR-017](../decisions/017-azure-container-apps-hosting.md)). |

Pharmacy, insurance and payer systems are out of scope entirely.

---

## Domain Concept Relationships

```mermaid
erDiagram
    CASE ||--o| CARE_PLAN : "has (activated at intake)"
    CARE_PLAN ||--|{ MILESTONE : contains
    CASE ||--o{ OBSERVATION : receives
    CASE ||--o{ ALERT : "is about"
    CASE ||--o{ TASK : "is about"
    CASE ||--o{ APPOINTMENT : schedules
    CASE ||--o{ NOTIFICATION : "is about"
    CASE ||--o{ AUDIT_RECORD : "is recorded in"

    OBSERVATION }o--o{ ALERT : "raises or repeats"
    MILESTONE ||--o| ALERT : "missed raises"
    ALERT ||--o| TASK : "creates one"
    ALERT ||--o{ NOTIFICATION : "raised or escalated triggers"
    TASK }o--o| MILESTONE : "completion completes"
    APPOINTMENT }o--o| MILESTONE : "completion completes"
    APPOINTMENT ||--o{ NOTIFICATION : "missed triggers"
```

Each relationship that crosses a context is carried by an integration event, never by a shared table or a call between
contexts ([ADR-014](../decisions/014-right-sized-service-decomposition.md)).

### Concept flow (simplified)

```mermaid
flowchart LR
    A[Intake] --> B[Case]
    B --> C[Care Plan]
    C --> D[Milestones]

    B --> E[Observations]
    E --> F{Rules}
    D -- missed --> F

    F --> G[Alerts]
    G --> H[Tasks]
    G --> I[Notifications]

    H --> J[Coordinator Action]
    J --> K[Appointments]
    H -- completed --> D
    K -- completed --> D
    K -- missed --> I

    B & G & H & K & I --> L[Audit Trail]
    B & G & H & K & I --> M[Dashboard and Case Timeline]
```

---

## Cross-References

- [Architecture](../architecture/README.md) — the contexts, containers and flows that implement these concepts
- [Service catalog](../architecture/service-catalog.md) — each context's API and events
- The v0.6 [PRD](../archive/v0.6/product/prd.md) (archived; its functional requirements FR-1 to FR-10 are still cited by number), [core workflows](../archive/v0.6/product/core-workflows.md) and [user personas](../archive/v0.6/product/user-personas.md)
