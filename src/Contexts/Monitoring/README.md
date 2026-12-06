# Monitoring

The monitoring bounded context ([ADR-014](../../../docs/decisions/014-right-sized-service-decomposition.md)): the
readings a patient's devices and care team record after discharge, the rules that grade them
([#70](https://github.com/artemsemdev/CareBridge/issues/70)), the alerts the rules raise
([#72](https://github.com/artemsemdev/CareBridge/issues/72)) and the alerts for care-plan milestones that care-management
reports missed ([#71](https://github.com/artemsemdev/CareBridge/issues/71)). It replaced
the v0.6 Observation Service and Care-Gap Engine ([#76](https://github.com/artemsemdev/CareBridge/issues/76)). The context was scaffolded from the `carebridge-context` template
([templates/carebridge-context](../../../templates/carebridge-context/README.md)) and started with observation
ingestion ([#69](https://github.com/artemsemdev/CareBridge/issues/69)).

| Project | What it holds | Status |
|---------|---------------|--------|
| `Monitoring.Domain` | The `Observation` aggregate and the coded observation catalog (`ObservationType`), with the unit, value and time rules; the rules engine (`Rules/`: the rule catalog, threshold and trend rules, rule hits) and its versioned JSON definitions; the `Alert` aggregate, its lifecycle and de-duplication (`Alerts/`). No infrastructure. | Ingestion (#69), rules (#70) and alerts (#72) done |
| `Monitoring.Api` | The host: the ingestion and query slices, rule evaluation on a durable local queue, alert raising, escalation and the triage API, the consumer of care-management's `milestone-missed`, the observation-types endpoint, `MonitoringDbContext` and its migrations, messaging and telemetry. | Ingestion (#69), rule evaluation (#70), alerts (#72), missed-milestone alerts (#71) and the FHIR Observation export (#115) done |
| `Monitoring.Contracts` | `ObservationRecorded` and the alert events `AlertRaised`, `AlertAcknowledged`, `AlertResolved`, `AlertEscalated` (see [Integration events](#integration-events)). The only project other contexts may reference. | Done (#69, #72) |
| `Monitoring.Migrator` | Applies the migrations, creates Wolverine's message store and seeds a synthetic week of readings. Runs before the API. | Done (#69) |

Tests: `tests/Monitoring.Domain.Tests` (unit and CsCheck property-based tests, ADR-019 layers 1 and 2),
`tests/Monitoring.Api.Tests` (the API through `WebApplicationFactory` on PostgreSQL, the authorization matrix and the
OpenAPI contract, layers 3 and 6) and `tests/Monitoring.Integration.Tests` (the migrator and the integration event
against PostgreSQL and the Service Bus emulator, layers 4 and 5); see [Tests](#tests).

## Domain model

```text
Monitoring.Domain/
├── Common/         AggregateRoot, IDomainEvent, DomainError, Result<T> (a union)
├── Observations/   Observation, ObservationType (the catalog), Measurement, EffectiveTime, ObservationSource,
│                   ObservationRecorded
└── Rules/          RuleCatalog, ThresholdRule (ThresholdBand), TrendRule (TrendCriterion), RuleHit (RuleEvidence),
    │               RuleReference, Severity, the definition parser and RuleCatalogException
    └── Definitions/  one versioned JSON file per rule, embedded in the assembly, and their JSON Schema
```

Factories return `Result<T>`, a C# 15 union of the value and a `DomainError`; the only error kind so far is
`ValidationFailed(field, problem)`, which the API turns into a `400` field error. Messages name the rule, never the
rejected value.

### Observation types

`ObservationType` is a closed catalog: a LOINC code, the one UCUM unit the context records it in, and a plausible
range. A value outside the range is a device artefact or a typing error (7.5 kg typed for 75 kg, a heart rate of 0 from
a loose sensor) and is refused at ingestion; whether a plausible value is **abnormal** is the rules engine's question
(#70), with its own thresholds inside these ranges.

| Code | Display | Unit (UCUM) | Plausible range |
|---|---|---|---|
| `8867-4` | Heart rate | `/min` | 20 to 300 |
| `8480-6` | Systolic blood pressure | `mm[Hg]` | 40 to 300 |
| `8462-4` | Diastolic blood pressure | `mm[Hg]` | 20 to 200 |
| `59408-5` | Oxygen saturation by pulse oximetry | `%` | 50 to 100 |
| `29463-7` | Body weight | `kg` | 20 to 350 |
| `2339-0` | Glucose in blood | `mg/dL` | 20 to 600 |
| `8310-5` | Body temperature | `Cel` | 30 to 45 |

The ranges keep the legacy Observation Service's bounds where it had one; diastolic pressure and SpO2 are new (SpO2 is
`59408-5`, pulse oximetry, rather than the arterial `2708-6`: every reading comes from a fingertip oximeter). Glucose
stays in mg/dL, as in the legacy service and the rule catalog. [Observation
reference](../../../docs/domain/observation-reference.md) puts each type's code, unit, plausible range and alert
thresholds per severity in one table, with the LOINC and UCUM checks; `ObservationReferenceDocTests` keeps it in step
with the catalog and the rule files.

### The rules of a reading

| Rule | Where | Field |
|---|---|---|
| The code is in the catalog (trimmed, exact) | `ObservationType.FromCode` | `code` |
| The unit is the code's UCUM unit, exactly and case-sensitive: `mmHg`, `bpm`, `°C` and `cel` are refused, and the message names the code to send | `Measurement.Create` | `unit` |
| The value is within the plausible range, bounds included | `Measurement.Create` | `value` |
| The value has at most 2 decimal places (the column is `numeric(6,2)`) | `Measurement.Create` | `value` |
| The effective time is at most 5 minutes ahead of the server's clock (a device clock may run fast) and at most 365 days old | `EffectiveTime.Create` | `effectiveAt` |
| The case id is not empty; the source is `manual` or `device` | `Observation.Record` | `caseId`, `source` |

The effective time is stored in UTC, truncated to the microsecond (PostgreSQL's precision), so the response of `POST`
and every later read carry the same instant. The recorded time comes from the host's clock, which
`DatabasePrecisionTimeProvider` truncates the same way. An observation never changes after it is recorded.

**No case lookup.** Monitoring keeps no copy of the caseload, so a reading for a case id the context has never heard of,
or for a closed case, is stored and evaluated like any other. #71 decided against a projection of active cases (see
[Missed milestones](#missed-milestones)): refusing such readings would need one, and it would lag care-management, so a
reading for a case opened a moment ago would be refused until `case-opened` arrived. The callers that record readings
(the BFF for the care team, the device simulator) only know the case ids they were given.

## Rules

The rules engine (#70) grades readings. It is pure domain code in `Monitoring.Domain/Rules`: no I/O, no clock of its
own, no knowledge of alerts. `RuleCatalog.Evaluate(recorded, history, now)` takes new observations and the stored
readings the trend rules need, and returns `RuleHit`s.

### Rules as configuration

Every rule is a JSON file in `Monitoring.Domain/Rules/Definitions`, named `<id>.v<version>.json` and embedded in the
assembly (like care-management's care plan templates). `RuleCatalog.LoadEmbedded()` reads and validates every file
when the host starts: one invalid file stops the host with a `RuleCatalogException` that lists every problem of every
file, and the same checks run in `RuleLoadValidationTests`. `rule-definition.schema.json` is the editor's schema; the
parser is the authority.

```json
{
  "$schema": "./rule-definition.schema.json",
  "id": "threshold.systolic-blood-pressure",
  "version": 1,
  "title": "Systolic blood pressure above 140 mm[Hg]",
  "observationCode": "8480-6",
  "basis": "Where the limits come from.",
  "bands": [
    { "severity": "Medium", "above": 140, "title": "Elevated systolic blood pressure" },
    { "severity": "High", "above": 160, "title": "High systolic blood pressure" },
    { "severity": "Critical", "above": 180, "title": "Critical systolic blood pressure" }
  ]
}
```

A trend rule has `criteria` instead of `bands`: `{ "severity": "High", "windowHours": 48, "riseAbove": 2, "title": "..." }`.

- **Stable id and version.** The id (`threshold.<name>` or `trend.<name>`) never changes; it names the rule in logs,
  metrics and, with #72, in every alert. The version is the definition's: changing a limit, a severity or a window
  means a **new file** with the next version, and the old file stays, so a hit names exactly the thresholds that
  produced it. The catalog evaluates the latest version of each id.
- **What the loader refuses**: an id that does not match its kind or file name, a version below 1, a code outside the
  observation catalog, a missing or overlong title or basis, a threshold rule without bands or a trend rule without
  criteria (or with the other kind's), a band with both or neither of `above` and `below`, a limit with more than two
  decimals or outside the type's plausible range, bands that are not strictly more severe outward, duplicate limits,
  a `below` limit above an `above` limit, a window outside 1 to 720 hours, a rise that is not positive or not smaller
  than the plausible range, two criteria with the same window, an unknown severity or property, two files with the
  same id and version, and two threshold rules for one type.
- **No per-environment overrides.** The thresholds are not options that `appsettings` or environment variables can
  change. An override would make the rule id and version stop identifying the thresholds that raised an alert (the same
  `threshold.heart-rate v1` would mean 120 in one deployment and 130 in another), and every override would need the
  same validation and tests as the files. A deployment that needs other limits adds a version of the file, reviewed
  like any change.

Severities are `Low`, `Medium`, `High` and `Critical`; no rule uses `Low` yet.

### Threshold rules

A threshold rule grades a single reading against bands. A band contains the values strictly beyond its limit
(`above: 140` is 140.01 and up), so the limit itself is normal, as in v0.6. When bands nest, **the most severe band
that contains the value wins**: 185 mm[Hg] is in the medium, high and critical bands and is critical. The values
between the highest `below` limit and the lowest `above` limit are the normal range and raise nothing.

| Rule id (v1) | Code | Bands | Source |
|---|---|---|---|
| `threshold.systolic-blood-pressure` | `8480-6` | Medium > 140, High > 160, Critical > 180 | v0.6 `ThresholdEvaluator` (TE-01 to TE-05, TE-18) |
| `threshold.diastolic-blood-pressure` | `8462-4` | Medium > 90, High > 100, Critical > 120 | **New in v2**, pending clinical review: the diastolic limits that pair with the systolic ones |
| `threshold.heart-rate` | `8867-4` | High > 120, High < 50 | v0.6 (TE-06 to TE-08) |
| `threshold.oxygen-saturation` | `59408-5` | High < 94, Critical < 90 | v0.6 (TE-09 to TE-11, TE-19) |
| `threshold.blood-glucose` | `2339-0` | High > 300, High < 70 | v0.6 (TE-12 to TE-14) |
| `threshold.body-temperature` | `8310-5` | Medium > 38.5 | v0.6 (TE-15, TE-16) |

Body weight has no threshold rule: an absolute weight says nothing on its own (TE-17); its rule is the trend. The
[observation reference](../../../docs/domain/observation-reference.md) lists every type's bands by severity.

### The weight-gain trend

`trend.weight-gain` v1 (`29463-7`) follows a case's weights over time, the sign of fluid retention in heart failure:

| Criterion | Severity |
|---|---|
| A rise of **more than 2 kg within 48 hours** | High |
| A rise of **more than 2.5 kg within 7 days** (168 hours) | Medium |

Exactly:

- **Window.** For a reading A (the *anchor*), the window of a criterion is `[A.effectiveAt - window, A.effectiveAt]`,
  both ends included, and only the case's weights are in it. Time is the effective time, not the recorded time.
- **Gain.** The rise at A is A's value minus the **lowest** weight in the window (the *baseline*; the earliest of equal
  lowest weights, then the lowest id). It is a rise over the trough, not over the first reading of the window, so a
  gain is found however the readings in between move. A loss is never a hit.
- **Met** when the rise is strictly greater than the criterion's limit (exactly 2 kg is not a hit). When both
  criteria are met at one anchor, the more severe wins: one hit per anchor, never two.
- **Hit.** The hit names the anchor as its observation and carries the evidence: the baseline and the anchor (ids,
  values, units, effective times), the rise, the limit and the window.
- **Order and batches.** Readings may arrive late, out of order, or in one batch. Evaluation looks at every anchor the
  new readings can change: each new reading, and each stored reading within 7 days after a new one (a late reading can
  become the baseline of a later anchor). An anchor is reported only when a new reading takes part in its hit, as the
  anchor or as the baseline, so a series gives the same hits in any order and however it is split into requests
  (`TrendRuleProperties` checks random orders and splits). A late reading can lower the baseline of an anchor already
  reported and report it again with a larger rise: that repeat is for #72's de-duplication, by rule id and anchor.

`HeartFailureWeek` (`Monitoring.Domain.Tests`) is the demo patient's week: 82.4, 82.6, 82.4, 82.6, 83.5, 84.8 and
85.7 kg. Days 6 and 7 each rise 2.2 kg within 48 hours (High); the 3.3 kg over the week also meets the 7-day criterion,
but the 48-hour one is more severe.

### Evaluation pipeline

```text
POST /observations[:batch] --> ObservationIngestion --> one transaction: the observations
                                                        + observation-recorded (outbox)
                                                        + EvaluateObservationRules (durable local queue)
                           <-- 201 / 200: the request does not wait for the rules
local queue "rule-evaluation" --> EvaluateObservationRulesHandler
    loads the observations by id, and each case's weights within 7 days of them
    RuleCatalog.Evaluate --> IRuleHitHandler --> RuleHitAlerting: alerts, alert-raised, scheduled escalations
                                             (same transaction as the handled message)
```

- **Durable hand-off.** `RuleEvaluationQueue` stages one `EvaluateObservationRules` (the request's observation ids)
  through the same Wolverine EF Core outbox as `observation-recorded`, in the same transaction as the observations: a
  stored observation is always evaluated, and a refused request or a replay stages nothing. After the commit Wolverine
  runs the handler on the local queue `rule-evaluation`, whose inbox is durable (`wolverine_incoming_envelopes`); no
  broker is involved. If the process stops first, the durability agent runs the message again.
- **Failure and retry.** The handler follows the messaging building block's error policy: retried in process after
  200 ms and 1 s, then moved to `wolverine_dead_letters`, which the dead-letter monitor counts; a lost race for an alert
  is retried sooner and more often (see [De-duplication](#de-duplication)). The handler runs in one transaction with
  the inbox, so the alerts the port writes commit with the handled message. A retry evaluates again and may hand the
  same hits to the port again: the port is idempotent.
- **Latency.** The rules never run inside the request, so the ingestion budget holds (500 readings in under a second,
  `RecordObservationBatchTests`); `RuleEvaluationTests.Record_DoesNotWaitForTheRules` holds the port and shows that the
  request answers anyway.

### The port to alerts

`Features/EvaluateRules/IRuleHitHandler` receives the hits of one evaluation:
`HandleAsync(IReadOnlyList<RuleHit>, MonitoringDbContext, CancellationToken)`, on the handler's context and in its
transaction, and returns the messages to cascade (`OutgoingMessages`). A `RuleHit` carries the rule (`RuleReference`:
id, version, kind), the severity, the observation type, the case id, the anchor observation id, a title, a description
(which contains the reading: PHI) and the evidence. Its implementation is `Features/RaiseAlerts/RuleHitAlerting` (see
[Alerts](#alerts)): it keeps the interim handler's log (one structured log per hit: rule id and version, severity, kind,
code, case id, observation id, evidence observation ids; never the values, title or description) and its metric
`carebridge.rule_hits.recorded`, and turns the hits into alerts. The context is passed in, not injected, so the port
always writes in the evaluation's transaction. Register it as a plain type mapping (`AddScoped<IRuleHitHandler,
RuleHitAlerting>()`): Wolverine generates the handler's code from the registration and refuses an opaque factory lambda.

## Alerts

An `Alert` (`Monitoring.Domain/Alerts`) is something about a case that needs a person: a reading a threshold rule graded
as abnormal (`threshold`), a trend in a case's readings (`trend`) or, from #71, a missed care-plan milestone
(`missedMilestone`). It records what raised it (rule id and version, the observation code, the anchor observation, the
evidence, or the milestone id), its severity and where triage stands.

**Two times.** `raisedAt` is when monitoring raised the alert, by its own clock: the acknowledgement SLA, escalation, the
de-duplication window, coordination's task SLA and the latency budgets count from it, because nobody can act on an alert
before it exists. A rule alert's `effectiveAt` is when the reading that raised it was taken (the effective time of the
anchor observation, from the evidence), and a missed-milestone alert has none. They differ when a reading arrives late:
a device's batch, or the synthetic data generator's back-dated history (#306). `alert-raised` carries both, and insights
counts an alert on the day of its reading.

### Lifecycle

```text
          acknowledge               resolve (note)
  Open ---------------> Acknowledged ---------------> Resolved
    |                                                    ^
    +----------------------- resolve (note) -------------+     escalation: a fact on an Open Critical alert, status unchanged
```

- **Open → Acknowledged** records who (the token's `sub`) and when. **Open or Acknowledged → Resolved** needs a note of
  1 to 1000 characters (trimmed) and records who and when. Resolved is terminal.
- **Open → Resolved directly is allowed.** The PRD (FR-4) lists "dismissed" as a triage outcome: a clinician who sees at
  a glance that a reading needs no follow-up resolves it with a note. The alert then has no acknowledgement, so the
  acknowledgement time (and any SLA report built on it) is never faked.
- Every other move (acknowledging an acknowledged or resolved alert, anything on a resolved one) is
  `DomainError.InvalidTransition`, a `409` problem, and changes nothing. `Alert.TargetStatus` is the state machine.
- **Escalation** is a recorded fact, not a status: an Open Critical alert that nobody acknowledged within
  `Monitoring:Alerts:CriticalAcknowledgementSla` (default 15 minutes, 1 second to 1 day) gets `escalatedAt` and
  publishes `alert-escalated`; it stays Open, so acknowledging and resolving work the same afterwards. Only Critical
  alerts escalate; an acknowledged or resolved alert never does; escalating twice changes nothing.

### De-duplication

The hits of one rule for one case collapse into one alert while it is current (`AlertDeduplication.Decide`):

1. **Duplicate** when an alert of the rule for the case already holds the hit's observation (`observation_ids`): the
   evaluation was retried, redelivered, or the trend rule reported the same anchor again. Nothing changes.
2. **New alert** when the case has no current alert of the rule: none was raised, or the last one was resolved.
3. **New alert** when the hit is **more severe** than the current alert: a critical reading must not disappear into an
   acknowledged high alert.
4. **New alert** when the hit was evaluated more than `Monitoring:Alerts:DeduplicationWindow` (default 24 hours, 1
   second to 30 days) after the current alert was **raised**, so a problem that persists for days is raised again and a
   stream of readings cannot keep one alert open forever.
5. Otherwise a **repeat**: the observation joins `observationIds`, `repeatCount` grows and `lastOccurredAt` moves; the
   severity, evidence and status stay as they are, and nothing is published.

An acknowledged alert still absorbs repeats (its readings are being looked at); a new alert in case 3 or 4 takes over
as the case's current alert of the rule. The hits of one evaluation are decided in a fixed order (by case and rule, the
most severe first, then the oldest anchor), so a batch with several abnormal readings of one rule raises one alert at
the highest severity, whatever order the readings came in.

**Race safety.** At most one alert per case and rule is current: `alerts.deduplication_key` holds the rule id while the
alert absorbs repeats, under the partial unique index `ux_alerts_case_id_deduplication_key`. Two evaluations of the same
case that both decide to raise cannot both commit; the loser's transaction (alert, events and inbox row) rolls back.
Two evaluations that both count a repeat meet the alert's `xmin`. Either way `EvaluateObservationRulesHandler` retries
the evaluation quickly (`LostRaceRetryDelays`: 50 ms to 1.5 s, six times; other failures keep the building block's
policy), and the retry finds the winner's alert. A missed-milestone alert has no rule: the unique index
`ux_alerts_milestone_id` makes it one per milestone.

### Raising, escalating, missed milestones

- `RuleHitAlerting` adds the alerts to the evaluation's context and stages, through `AlertOutbox`, `alert-raised` and,
  for a Critical alert, an `EscalateAlert` scheduled at raised time + SLA on the durable local queue `alert-escalation`.
  Wolverine commits the alerts, the events, the scheduled message and the handled evaluation in one transaction: an
  alert that is not stored sends nothing, and a stored Critical alert always has its escalation scheduled. The metric
  `carebridge.rule_hits.recorded` is still emitted for every hit.
- `EscalateAlertHandler` runs `AlertEscalator` when the message is due, with the host's clock. The escalator loads the
  alert and asks the aggregate; it is idempotent (an alert escalated, acknowledged or resolved in the meantime, or gone,
  is left alone), and a message that fires early (clock skew between replicas) is scheduled again for the due time.
  Tests call `AlertEscalator.EscalateAsync(id, now)` with explicit instants instead of waiting 15 minutes; the
  integration tests run the real scheduled message with a 3-second SLA.
- `MissedMilestoneAlerting.RaiseAsync(db, MissedMilestone, now, ct)` is the entry point of `MilestoneMissedHandler`, the
  handler of care-management's `milestone-missed` (see [Missed milestones](#missed-milestones)): it raises a
  `missedMilestone` alert unless one names the milestone already (in any status), on the handler's context, and returns
  the `OutgoingMessages` to cascade. A redelivered event raises nothing; a concurrent delivery loses on the unique index
  and its retry finds the alert.

### Missed milestones

Care-management owns the care plan and decides when a milestone is missed: its milestone scheduler (#64) marks a due
milestone **Missed** once it is past its grace period and publishes `carebridge.care-management.milestone-missed` v1
through its outbox (#65). Monitoring consumes that event (#71) and runs **no due-date scheduler of its own**: a second
scheduler would duplicate care-management's rules (the grace period, the UTC calendar, what counts as done) and could
disagree with them.

```text
care-management: MilestoneScheduler --> Due -> Missed --> milestone-missed (outbox) --> topic ...milestone-missed.v1
monitoring:      subscription "monitoring" --> durable inbox --> MilestoneMissedHandler
                 --> MissedMilestoneAlerting: one alert per milestone, alert-raised (same transaction as the inbox row)
```

- **The consumer.** `Features/RaiseMissedMilestoneAlerts/MilestoneMissedHandler` is a Wolverine handler on the context's
  subscription (`Subscribe<MilestoneMissed>()`; the AppHost declares the subscription). It takes the `MonitoringDbContext`,
  so the alert, its `alert-raised` and the inbox row commit together. The alert's raised time is the host's clock when
  the event is handled; the event's `missedAt` is in the description.
- **Severity: always High** (`MissedMilestoneAlertPolicy`). It is the v0.6 care-gap engine's severity for every missed
  milestone (its milestone scan, deleted with the legacy care plan service in #217) and it fits what the alert means:
  follow-up that did not happen, already days late, which a coordinator should act on today, ahead of the medium
  readings. Not Critical: a Critical alert escalates when nobody acknowledges it within 15 minutes, which is for a
  reading that says the patient may be deteriorating now. Not by kind of milestone either: the event carries no kind,
  and grading by kind would need a projection of `care-plan-activated` (below). A pathway-specific severity is a later,
  additive change of the policy.
- **Title and description**, from the event and without PHI: `Missed care-plan milestone: follow-up-call-48h` and
  `Milestone follow-up-call-48h was due on 2026-12-01 and was neither completed nor skipped within its grace period. Care
  management marked it missed on 2026-12-04 at 06:00 UTC.` The milestone code names a step of a care plan template; the
  template's free-text title stays in care-management.
- **At most one alert per milestone.** The durable inbox discards a redelivery of the same message id; a copy with a new
  id finds the milestone's alert and raises nothing; copies handled at once race on `ux_alerts_milestone_id`, and the
  loser's transaction rolls back and is retried at once (`MilestoneMissedHandler.Configure`, the same
  `LostRaceRetryDelays` as rule evaluation). A resolved missed-milestone alert is never raised again for the milestone.
- **Refused events.** An event without a case or milestone id breaks the producer's contract and can never succeed: it is
  dead-lettered at once (`NonTransientMessageException`) and counted by the dead-letter monitor.
- **No projection.** The event carries the case, the milestone, its code, its due date and when it was missed: all the
  alert needs. Monitoring keeps no `milestone_watch` or case projection and makes no call to care-management.

**No automatic resolution on `milestone-completed` or `milestone-skipped`.** Care-management never skips a missed
milestone, so `milestone-skipped` never follows `milestone-missed`. Since [#79](https://github.com/artemsemdev/CareBridge/issues/79)
`milestone-completed` can: a missed milestone is **completed late** when its follow-up task (coordination's
`missed-milestone-follow-up`, created from this alert) or an appointment is completed, and care-management publishes
`milestone-completed` for it ([late completion](../CareManagement/README.md#late-completion)). Monitoring still does
not consume it, on purpose:

- The alert is triaged by a person. The coordinator who worked the follow-up task resolves the alert with a note saying
  what was done, through the triage API; the late completion is the same coordinator's work seen from care-management.
- An automatic resolution would need a system actor and a generated note, which the triage API does not have, and
  would publish `alert-resolved` for a decision nobody made.
- A missed milestone stays missed in the alert's history either way: the alert records that the milestone was not
  done on time, which a late completion does not undo. A resolved missed-milestone alert is still never raised again.

If coordinators find missed-milestone alerts left open after their follow-ups, monitoring can subscribe to
`milestone-completed` and resolve the milestone's open alert as a system action (`ux_alerts_milestone_id` finds it).

**No automatic resolution on `case-status-changed` (Closed, Readmitted).** Closing a case says that follow-up ended, not
that its open alerts were looked at: an unacknowledged critical reading on a case closed the same afternoon still needs a
person, and a readmission is exactly the outcome the alerts exist to prevent, so they are evidence for the review.
Resolving them in bulk would also need a system actor and a note that the triage API does not have, and would publish
`alert-resolved` for alerts nobody handled, which would make "resolved within SLA" reports wrong. They stay in the queue,
filterable by `caseId`. Closing a case cancels its care plan in the same transaction, so the scheduler marks no milestone
of a closed case missed afterwards. Whether the queue should hide or auto-close the alerts of closed cases is a product
decision for the triage queue (#75) and would need the case projection this context does not keep.

### Triage API

| Endpoint | Permission | What it does |
|---|---|---|
| `GET /api/v1/alerts` | `alerts.read` | The triage queue in pages, in **triage order**: severity descending, then raised time ascending (the oldest unhandled first), the id breaking ties; the cursor carries all three. Filters combine with AND: `status` (`open`, `acknowledged`, `resolved`), `severity` (`low` to `critical`) and `type` (`threshold`, `trend`, `missedMilestone`), each repeatable (OR among its values); `caseId`; `escalated` (`true`/`false`). Every item has its `etag`. |
| `GET /api/v1/alerts/{id}` | `alerts.read` | One alert; its version in the `ETag` header and the `etag` field. `404` when it does not exist. |
| `POST /api/v1/alerts/{id}:acknowledge` | `alerts.triage` | Open → Acknowledged. No body. `If-Match` is required: `428` without it, `412` (with the current `ETag`) when stale, `409` when the status does not allow it. `200` with the alert and its new `ETag`. |
| `POST /api/v1/alerts/{id}:resolve` | `alerts.triage` | Open or Acknowledged → Resolved: `{ "note": "..." }`, 1 to 1000 characters (`400` otherwise). Same `If-Match` rules and status codes as acknowledge. |
| `POST /api/v1/alerts:batchAcknowledge` | `alerts.triage` | `{ "items": [ { "id", "etag" } ] }`, 1 to 100 alerts, each id once, each etag a strong entity tag as the list gives it (`400` otherwise, and nothing is acknowledged). **Not atomic**: each item runs in its own transaction, and the response is `200` with one result per item, in request order: `outcome` `acknowledged` (with the alert and its new `etag`), `notFound`, `preconditionFailed` (stale; `etag` is the current version) or `conflict` (acknowledged or resolved already), plus a `detail` for the user. A stale or handled alert never undoes the others, and a coordinator acknowledging a page of alerts sees exactly which ones changed under them. |
| `GET /api/v1/alerts:summarize` | `alerts.read` | The counters of the queue, for every case or one (`caseId`): `open` and `acknowledged` counts by severity (with `total`), and `escalated`, the open alerts that are escalated. Resolved alerts are not counted. |

Coordinators and clinicians (Cora, Dr. Lee) read and triage; the operations manager (Omar) reads the queue and the
counters but cannot triage; the auditor (Ava) has neither (ADR-018 §4, `AuthorizationMatrixTests`). Through the BFF the
routes are `/api/monitoring/v1/alerts...`. An alert in JSON:

```json
{
  "id": "019ae1a0-7b2c-7d3e-8f40-5a6b7c8d9e01",
  "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90",
  "type": "threshold",
  "severity": "critical",
  "status": "open",
  "title": "Critical oxygen saturation",
  "description": "Oxygen saturation of 86 % is below 90 %.",
  "ruleId": "threshold.oxygen-saturation",
  "ruleVersion": 1,
  "observationCode": "59408-5",
  "observationId": "019ad6f2-3c4d-7e5f-8a6b-7c8d9e0f1a30",
  "observationIds": [ "019ad6f2-3c4d-7e5f-8a6b-7c8d9e0f1a30" ],
  "evidence": { "readings": [ { "observationId": "019ad6f2-...", "value": 86, "unit": "%", "effectiveAt": "..." } ], "limit": 90, "change": null, "windowStart": null, "windowEnd": null },
  "milestoneId": null,
  "raisedAt": "2026-12-01T08:00:01.204518+00:00",
  "lastOccurredAt": "2026-12-01T08:00:01.204518+00:00",
  "repeatCount": 0,
  "acknowledgedAt": null, "acknowledgedBy": null,
  "resolvedAt": null, "resolvedBy": null, "resolutionNote": null,
  "escalatedAt": null,
  "escalationDueAt": "2026-12-01T08:15:01.204518+00:00",
  "etag": "\"4711\""
}
```

The evidence values are written without trailing zeros, like an observation's value. `escalationDueAt` is set on an
Open Critical alert only: `raisedAt` plus the configured `CriticalAcknowledgementSla`, so the SPA's queue can count down
to the escalation (#75). It stays set once `escalatedAt` is, and is `null` once the alert is acknowledged or resolved.
The escalation itself was scheduled with the SLA in force when the alert was raised, so after a change of the setting
the two may differ for alerts raised before it.

## API

`Monitoring.Api` serves `/api/v1/observations`, per case `/api/v1/cases/{caseId}/observations`, the reference data
`/api/v1/observation-types` and the alerts (`/api/v1/alerts`, see [Triage API](#triage-api)); through the BFF the SPA
calls them as `/api/monitoring/v1/...` (ADR-018). Every endpoint needs a token for the audience
`carebridge-monitoring` and a permission (`AuthorizationMatrixTests`, ADR-018 §4): for observations, coordinators and
clinicians have both, the operations manager and the auditor neither.

| Endpoint | Permission | What it does |
|---|---|---|
| `POST /api/v1/observations` | `observations.record` | Records one reading: `{ caseId, code, value, unit, effectiveAt, source }`, every field required. `201` with `Location` and the observation. `Idempotency-Key` is **required**: a repeat replays the first response, a different body with the same key is a `422`. |
| `POST /api/v1/observations:batch` | `observations.record` | `{ items: [...] }`, 1 to 500 readings of one case or several, all or nothing (see below). `200` with `{ items }`, the observations in request order. `Idempotency-Key` is required. |
| `GET /api/v1/observations/{id}` | `observations.read` | One observation. `404` when it does not exist. |
| `GET /api/v1/observation-types` | `observations.read` | The observation catalog and its rules, not paged: for every type its `code`, `display`, UCUM `unit` and `plausibleRange` (`minimum`, `maximum`); its `thresholdRule` (`id`, `version`, `title`, `normalRange`, and `bands` most severe first, each with `severity`, `direction` `above` or `below`, `limit` and `title`), or `null`; and its `trendRules` (`id`, `version`, `title`, `criteria` with `severity`, `windowHours`, `riseAbove` and `title`). The SPA draws the bands on its charts (#74). |
| `GET /api/v1/cases/{caseId}/observations` | `observations.read` | The case's readings in pages (cursor pagination), newest effective time first, the id breaking ties. Filters combine with AND: `code` (repeat it for several), `effectiveFrom` (inclusive) and `effectiveBefore` (exclusive), so consecutive windows neither overlap nor leave a gap. The cursor is scoped to the case: a cursor of another case is a `400` on `cursor`. A case without readings has an empty first page. |

An observation in JSON:

```json
{
  "id": "019ad6f2-3c4d-7e5f-8a6b-7c8d9e0f1a20",
  "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90",
  "code": "8867-4",
  "display": "Heart rate",
  "value": 72,
  "unit": "/min",
  "effectiveAt": "2026-12-01T08:00:00+00:00",
  "source": "manual",
  "recordedAt": "2026-12-01T08:02:11.482915+00:00"
}
```

The value is written without trailing zeros (`72`, not the column's `72.00`), so the response of `POST` and every later
read are the same JSON. `source` is a camelCase string. Errors are RFC 9457 problems: a missing or invalid field is a
`400` with the field in `errors` (camelCase), `404` for an unknown observation, `409` and `422` from the idempotency
store. The OpenAPI document has an example for every request and response; its snapshot
`contracts/openapi/monitoring.v1.json` is the contract the SPA will generate its client from (#74). After an API change:

```bash
CAREBRIDGE_EXPORT_OPENAPI=true dotnet test tests/Monitoring.Api.Tests --filter "FullyQualifiedName~OpenApiSnapshotTests"
```

### Batch ingest

A batch is **all or nothing**. Every item is checked with the same rules as the single endpoint; if any item is
invalid, the response is one `400` validation problem that lists every problem of every item, keyed by position
(`items[3].value`, `items[7].unit`), and nothing is stored. Otherwise every reading is stored in one transaction, with
one `SaveChanges` and one `observation-recorded` per reading in the same outbox, and all of them carry the same
`recordedAt`.

Why not a partial success (`207` with a result per item):

- **One key, one outcome.** The `Idempotency-Key` covers the whole request. With all or nothing, a retry of the same
  batch either replays the stored success or meets the same validation problem; a partial success would make a retry
  of the "fixed" batch a different body under the same key, or a second copy of the readings that did go in.
- **One validation pipeline.** The batch items are the single endpoint's request type, checked by the same built-in
  validation and the same domain factories, so the two endpoints cannot disagree.
- **A simple contract for the device feed** (#73): a gateway sends a buffer, and either the buffer is stored or the
  gateway gets the exact list of readings to fix or drop and sends the rest again.

The limit of 500 keeps a batch well under a second: `RecordObservationBatchTests` stores 500 readings through the API
on PostgreSQL in one transaction (checked through `xmin`) and asserts that the request takes under one second.

### One write path

Both record endpoints go through `Features/Shared/ObservationIngestion`: add the observations, map their domain events
to `observation-recorded` in the outbox, stage their rule evaluation (see [Evaluation pipeline](#evaluation-pipeline)),
commit, count them in the metric.

### FHIR export: Observation

A reading can be read as an R4 `Observation` ([ADR-022](../../../docs/decisions/022-fhir-r4-facade-with-the-firely-sdk.md), #115), from
`Features/FhirExport`: `ObservationFhirSource` runs the REST API's own reads (`GetObservationHandler`, and
`ListCaseObservationsHandler` without a filter) and maps their `ObservationResponse` with `ObservationFhirMapper`, so
the export shows what `GET /api/v1/cases/{caseId}/observations` shows, under the same permission, `observations.read`,
newest effective time first, with the list's cursor scoped to the case. Read by id is `GET /fhir/r4/{type}/{id}` (`404` `OperationOutcome` for an id that is not a GUID or names nothing); the
search is `GET /fhir/r4/{type}?patient:identifier=https://carebridge.example/fhir/sid/case|{caseId}` with `_count`
(1 to 100, default 25) and the `cursor` of the `next` link, a `searchset` Bundle. Any other parameter is a `400`. The
endpoints come from `MapFhirExport<TSource>` in [`CareBridge.BuildingBlocks.Fhir`](../../BuildingBlocks/CareBridge.BuildingBlocks.Fhir/README.md), are not in
the OpenAPI document, and are declared in the CapabilityStatement that care-management serves for the whole base.

| R4 element | From |
|---|---|
| `id` | the observation id |
| `status` | `final`: a reading never changes |
| `category` | `vital-signs`, or `laboratory` for blood glucose (`http://terminology.hl7.org/CodeSystem/observation-category`) |
| `code` | the LOINC code (`http://loinc.org`) with its display; pulse oximetry (`59408-5`) also carries `2708-6`, which the R4 vital-signs profile requires |
| `subject` | the patient of the case: `{type: Patient, identifier: {system: https://carebridge.example/fhir/sid/case, value: case id}}`. Monitoring knows a reading's case, never its patient |
| `effectiveDateTime`, `issued` | when it was taken; when monitoring recorded it |
| `valueQuantity` | the value, with the UCUM unit (`http://unitsofmeasure.org`) as `code` and `unit` |
| `method` | `https://carebridge.example/fhir/CodeSystem/observation-source`: `device` or `manual` |

Blood pressure stays two observations (systolic `8480-6`, diastolic `8462-4`), as recorded, not one panel
(`85354-9`) with two components ([observation reference](../../../docs/domain/observation-reference.md)). The export
declares no profile (`meta.profile`); what it writes is validated against the R4 core resource only. Tests: `ObservationFhirMapperTests` (every
type and source, validated against R4 with the Firely validator), `ObservationFhirFacadeTests` (the `400`, `401`, `403`
and `404` outcomes without a database) and `ObservationFhirExportTests` (read, search, paging and a cursor of another
case on PostgreSQL), in `tests/Monitoring.Api.Tests/Fhir`.

## Persistence

`MonitoringDbContext` on PostgreSQL 18 (database `monitoring-db`), with the CareBridge conventions: snake_case names,
enums as text, UTC timestamps, the `xmin` concurrency token and the audit columns. Table `observations`: `id`,
`case_id`, `code` (the LOINC code, mapped to `ObservationType` by a value converter that refuses a code the catalog
does not know), `value numeric(6,2)`, `unit`, `effective_at`, `source`, `recorded_at`, and `created_by`, the subject of
the token that recorded it. Two indexes serve the case's list and the per-type windows the rules engine will read:
`(case_id, effective_at desc, id desc)` and `(case_id, code, effective_at desc, id desc)`.

Table `alerts` (migration `AddAlerts`): the alert's columns (`type`, `severity`, `status` as text; `title`,
`description`; `rule_id`, `rule_version`, `observation_code`, `observation_id`; the hit observations as
`observation_ids uuid[]`; the evidence as `jsonb`; `milestone_id`; `raised_at`, `last_occurred_at`, `repeat_count`;
`acknowledged_at`/`_by`, `resolved_at`/`_by`, `resolution_note`, `escalated_at`; `deduplication_key`), the audit
columns and `xmin` (the alert's ETag). A stored generated column `severity_rank` (Low 0 to Critical 3) gives the triage
order an index. Indexes: `ux_alerts_case_id_deduplication_key` (unique where the key is set: one current alert per case
and rule), `ux_alerts_milestone_id` (unique where set: one alert per missed milestone), `ix_alerts_triage`
(`severity_rank desc, raised_at, id`), `ix_alerts_case_id_rule_id` (de-duplication's reads) and
`ix_alerts_status_severity` (the summary).

## Integration events

`Monitoring.Contracts` holds the events the context publishes; their JSON Schemas are in
[contracts/events](../../../contracts/events/README.md) and the rules they follow in the
[event contract policy](../../../docs/architecture/event-contract-policy.md).

| Event | Published when | Payload |
|---|---|---|
| `carebridge.monitoring.observation-recorded` v1 | Every stored observation, one per item of a batch | `observationId`, `caseId`, `observationCode` (LOINC), `effectiveAt`, `recordedAt` |
| `carebridge.monitoring.alert-raised` v1 | A new alert (not a repeat or a duplicate) | `alertId`, `caseId`, `alertType`, `severity`, `raisedAt`, `ruleCode?` (the rule id), `ruleVersion?`, `observationId?`, `milestoneId?`, `effectiveAt?` (when the raising reading was taken; absent for a missed milestone) |
| `carebridge.monitoring.alert-acknowledged` v1 | Open → Acknowledged | `alertId`, `caseId`, `alertType`, `severity`, `raisedAt`, `acknowledgedAt`, `ruleCode?`, `milestoneId?`, `escalatedAt?` |
| `carebridge.monitoring.alert-resolved` v1 | → Resolved | `alertId`, `caseId`, `alertType`, `severity`, `raisedAt`, `resolvedAt`, `ruleCode?`, `milestoneId?`, `acknowledgedAt?` (absent for a direct resolve), `escalatedAt?` |
| `carebridge.monitoring.alert-escalated` v1 | An Open Critical alert passed its acknowledgement SLA | `alertId`, `caseId`, `alertType`, `severity`, `raisedAt`, `escalatedAt`, `ruleCode?`, `milestoneId?` |

The context consumes one event, from its own subscription `monitoring` (the AppHost declares it):

| Event | Producer | What monitoring does |
|---|---|---|
| `carebridge.care-management.milestone-missed` v1 | care-management (`CareManagement.Contracts`, the only other project the API references) | Raises the milestone's `missedMilestone` alert, at most once (see [Missed milestones](#missed-milestones)) |

**PHI-minimized.** The event says that a reading of a kind was taken for a case, not what it was: the value and unit
stay in the context. Rule evaluation runs inside monitoring (ADR-014), so no other context needs the reading; audit and
insights record and count the fact, and a screen that shows the value reads it from this API through the BFF. The type
is the LOINC code rather than an enum, so a new observation type is an additive change of the code set, not a breaking
change of the contract. `Features/Shared/IntegrationEventMapper.cs` maps the domain events, dequeued before the commit,
so an event is published if and only if its observation is stored; a refused request or a replay publishes nothing.

The alert events carry identifiers, codes, the type and severity and the lifecycle's instants: never the title,
description, evidence or resolution note (they can describe the patient), and not the user either. The acting user is
the token's `sub`, which is not a GUID in this realm (`synthetic-persona-cora`) and which the contract's PHI guard
would refuse as free text; it stays on the alert (`acknowledgedBy`, `resolvedBy`) and in the audit columns. Every
alert event is staged in the same transaction as the change (the evaluation's for `alert-raised`, the command's for
the others), so an event is published if and only if the change is stored.

`carebridge.observations.recorded` on the `CareBridge.Monitoring` meter counts stored observations by
`carebridge.observation.source` (`Manual`, `Device`); `carebridge.rule_hits.recorded` counts rule hits by
`carebridge.rule.kind` (`Threshold`, `Trend`) and `carebridge.rule_hit.severity`. Readings, cases and observations are
never a tag. The evaluation has its own span, `EvaluateObservationRules`, with the number of observations, of hits and
of alerts raised. Alerts add `carebridge.alerts.raised` (by `carebridge.alert.type` and `carebridge.alert.severity`),
`carebridge.alerts.transitioned` (by `carebridge.alert.action`: `Acknowledge`, `Resolve`, `Escalate`) and
`carebridge.rule_hits.deduplicated` (by `carebridge.deduplication.outcome`: `Repeat`, `Duplicate`), each recorded
after its transaction committed; an alert or a case is never a tag.

## Demo data

The migrator seeds a synthetic week of home readings into an empty database (`DemoObservationSeeder`, ADR-010), for
three of care-management's demo patients: heart failure (`PT-900001`: a morning weight, blood pressure and heart rate
morning and evening), COPD (`PT-900002`: SpO2 and heart rate) and type 2 diabetes (`PT-900004`: glucose before meals,
typed in by the coordinator). 98 readings, computed rather than random, so every run seeds the same series; the
heart-failure weight rises by 1.1 kg a day over the last three days, 2.2 kg within 48 hours on each of the last two,
which `trend.weight-gain` grades as high (`MigratorTests` evaluates the seeded weights). The running API does not
evaluate the seeded readings: they bypass ingestion, so no evaluation is queued for them, and the migrator seeds **no
alerts**: an alert in the demo comes from a reading that goes through the API (the device simulator, #73), so it has
real evidence, its events and, when Critical, its scheduled escalation.
Each reading goes through `Observation.Record` with the same checks as the API. It does nothing when the table already
has an observation.

The readings use the demo caseload's fixed case ids, which end in the patient reference's digits:
`0190d000-0000-7000-8000-000000900001` for `PT-900001`, and so on. Care-management's demo seeder gives its cases the
same ids and the device simulator (`tools/DeviceSimulator`, #73) sends live readings for them, so all three line up
without referencing each other's projects. [Demo data](../../../docs/developer/demo-data.md) is the one list of them.

The device simulator records through `POST /api/v1/observations:batch` with its own client credentials token
(`azp` `carebridge-device-simulator`, role `Observations.Ingest`). The API trusts that client besides the BFF because the
AppHost sets `CareBridge:Security:MachineClients` (`TrustMachineClient`); the role grants `observations.record` only, so
the simulator can read nothing (`tests/Monitoring.Api.Tests/Security/AuthorizationMatrixTests.cs`).

## Tests

```bash
dotnet test tests/Monitoring.Domain.Tests
dotnet test tests/Monitoring.Api.Tests            # Docker for the [IntegrationFact] tests
dotnet test tests/Monitoring.Integration.Tests    # Docker: PostgreSQL and the Service Bus emulator
```

- **Unit tests**: every code, unit and range bound of the catalog, the unit, value, decimal-place and time rules, and
  the aggregate and its event. For the rules: the embedded definitions load, match their schema and the tables above;
  every refusal of the loader (`RuleLoadValidationTests`); each band's limit and the value just past it; the trend's
  windows, baseline, ties, losses, evidence and the heart-failure week. `ObservationReferenceDocTests` parses the tables
  of [docs/domain/observation-reference.md](../../../docs/domain/observation-reference.md) and compares them with the
  catalog, the rule files, the missed-milestone severity and the alert settings in `appsettings.json`.
- **Acceptance cases**: `ThresholdAcceptanceCasesTests` runs the 19 legacy threshold cases
  (`tests/AcceptanceCases/caregap/threshold-evaluator.json`, TE-17 included) through the rule catalog.
- **Property-based tests** (CsCheck): a value is accepted exactly when it is in range with at most two decimals and the
  unit is the code's; anything else is refused on the right field; an effective time is accepted exactly inside its
  window and comes back in UTC at microsecond precision. For the rules: severity never falls as a value moves away
  from the normal range, and a value in the normal range raises nothing; for the trend, lowering a weight never creates
  a hit, every hit's rise is above its limit within its window, and any order or split of a series into requests gives
  the same hits.
- **Mutation testing** of the rules (Stryker.NET) comes with the quality gates of M7.
- **API tests** (`Monitoring.Api.Tests`): recording with every validation error (each implausible range, display units,
  unknown codes, future and stale times, several problems at once, missing fields, malformed JSON), idempotent replay
  and `422`, the creator in the audit column, the round trip of `POST` and `GET`; the batch with its all-or-nothing
  refusal keyed by item, its limits and its replay, and 500 readings in one transaction in under a second; pagination
  without overlap or gap, the code and time filters (also with an offset), the cursor scoped to the case; the events
  each request stages (none for a refused batch or a replay); the rule evaluation pipeline (`RuleEvaluationTests`: the
  heart-failure week raises the weight-gain hits within a bounded wait, out-of-order requests raise the same hits, a
  critical systolic reading, one evaluation per request and none for a refused batch or a replay, and a request that
  answers while the port is held); the observation types; the authorization matrix of every endpoint and persona, and
  the OpenAPI snapshot. For alerts: the triage order and the cursor across severities, every filter, invalid filters;
  `GET` with its `ETag`; acknowledge and resolve with `428`, `412` (and the current `ETag`), `409` for every refused
  transition, `400` for the note, and the event each publishes (`alert-resolved` without the note); the batch
  acknowledge with every per-item outcome and every invalid request; the summary; and de-duplication (repeats within
  the window, a more severe hit, a hit after resolution, a redelivered evaluation that raises and publishes nothing,
  and concurrent evaluations of one case and rule that raise exactly one alert), the scheduled escalation and its
  run at explicit instants (not due, due, once only, not after an acknowledgement), and missed-milestone alerts, also
  delivered concurrently. For `milestone-missed` (`MilestoneMissedConsumerTests`): with a fake clock, the handler raises
  exactly one High alert at the clock's time however often it runs; through Wolverine it cascades `alert-raised` with
  the milestone id and schedules no escalation; a copy raises and publishes nothing; copies handled at once all succeed
  and store one alert; an event without a case is refused as non-transient.
- **Integration tests** (`Monitoring.Integration.Tests`): the migrator on an empty database (migrations, message store,
  demo readings) and again on a migrated one, and the API connected to the Service Bus emulator: a reading delivers
  `observation-recorded` with the CloudEvents properties and without the value or unit, and the outbox drains; an
  abnormal reading raises an alert within 30 s and delivers `alert-raised`; a Critical alert nobody acknowledges is
  escalated by its scheduled message (a 3-second SLA) and delivers `alert-escalated`; acknowledge and resolve deliver
  their events without the note. `MilestoneMissedConsumerTests` puts care-management's `milestone-missed` on its topic
  as care-management's host does and consumes it through the `monitoring` subscription: one High alert and one
  `alert-raised`; the same message redelivered, republished copies and concurrent copies still store one alert and
  publish one event, with no dead letter; a body written by hand from the committed JSON Schema is consumed (the
  consumer's side of the contract); an event without a case is dead-lettered at once.
- **Missed milestones across both contexts** (the acceptance test of #71, "a missed milestone in a test with a fake
  clock raises exactly one alert"): care-management's `IntegrationEventsTests.TheScheduler_DeliversMilestoneMissed_ExactlyOnce`
  runs the scheduler at instants of a fake clock and reads exactly one `milestone-missed` off the emulator, and
  monitoring's tests above turn that message into exactly one alert. `AppHostSmokeTests` joins the halves on the real
  AppHost: the demo caseload's overdue milestones are marked missed by care-management's scheduler and monitoring logs
  the alert it raised (the real clock there: the AppHost's processes take no fake clock). Hosting both APIs in one
  test process instead would need extern aliases for their two top-level `Program` types and a test project that
  references two contexts' APIs; the two halves meet on the same contract type and the same wire format, so they prove
  the same chain.
- **Alert unit and property tests** (`Monitoring.Domain.Tests/Alerts`, `Properties/AlertProperties`): the state machine
  for every status and action, every refused transition, escalation, repeats and every branch of de-duplication; any
  sequence of actions follows the state machine and records exactly its facts; any stream of hits with retries keeps
  one current alert and every observation in exactly one alert.
- **Contract tests** (`tests/Contracts.Tests`): the schema, snapshot and PHI guard of `ObservationRecorded` and the
  four alert events. The schema of the consumed `milestone-missed` is care-management's, checked there; its consumer
  side is the hand-written body above.

## Wire it into the AppHost

`src/AppHost/CareBridge.AppHost/AppHost.cs`:

```csharp
// Missed-milestone alerts (#71): monitoring's subscription on care-management's milestone-missed.
messaging.AddCareBridgeIntegrationEvent<CareManagement.Contracts.MilestoneMissed>("monitoring", "audit");

// observation-recorded carries no reading, so only audit subscribes for now.
messaging.AddCareBridgeIntegrationEvent<Monitoring.Contracts.ObservationRecorded>("audit");

// The alert lifecycle (#72). Notifications (#80) subscribes to raised and escalated alerts; insights (M7) adds its own.
messaging.AddCareBridgeIntegrationEvent<Monitoring.Contracts.AlertRaised>("notifications", "audit");
messaging.AddCareBridgeIntegrationEvent<Monitoring.Contracts.AlertAcknowledged>("audit");
messaging.AddCareBridgeIntegrationEvent<Monitoring.Contracts.AlertResolved>("audit");
messaging.AddCareBridgeIntegrationEvent<Monitoring.Contracts.AlertEscalated>("notifications", "audit");

var monitoring = builder.AddCareBridgeContext(
        "monitoring",
        apiProjectPath: "../../Contexts/Monitoring/Monitoring.Api/Monitoring.Api.csproj",
        migratorProjectPath: "../../Contexts/Monitoring/Monitoring.Migrator/Monitoring.Migrator.csproj",
        postgres)
    .WithCareBridgeMessaging(messaging)
    .WithCareBridgeIdentity(identity);   // audience carebridge-monitoring; in Azure, parameter monitoring-api-client-id

bff.WithContextRoute(monitoring.Api);    // /api/monitoring/... through the BFF
```

The resources are `monitoring-db`, `monitoring-migrator` (run to completion before the API starts) and `monitoring`.
In Azure the API accepts tokens with its own app registration's client ID in `aud` (parameter
`monitoring-api-client-id`, `CAREBRIDGE_MONITORING_API_CLIENT_ID` for `scripts/azure/deploy.sh`) and the BFF's in
`azp`. `infra/azure` has the context's Container App, migration job, managed identities and role assignments (Data
Sender and Data Receiver on the namespace), and the topics and the `monitoring` subscription in
`messaging/messaging.bicep` (`scripts/ci/verify-azure-infra.sh --update` regenerates it).
