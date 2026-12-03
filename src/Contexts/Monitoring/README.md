# Monitoring

The monitoring bounded context ([ADR-014](../../../docs/decisions/014-right-sized-service-decomposition.md)): the
readings a patient's devices and care team record after discharge, the rules that grade them
([#70](https://github.com/artemsemdev/CareBridge/issues/70)) and, with #72, the alerts the rules raise. It will replace
the v0.6 Observation Service and Care-Gap Engine. The context was scaffolded from the `carebridge-context` template
([templates/carebridge-context](../../../templates/carebridge-context/README.md)) and started with observation
ingestion ([#69](https://github.com/artemsemdev/CareBridge/issues/69)).

| Project | What it holds | Status |
|---------|---------------|--------|
| `Monitoring.Domain` | The `Observation` aggregate and the coded observation catalog (`ObservationType`), with the unit, value and time rules; the rules engine (`Rules/`: the rule catalog, threshold and trend rules, rule hits) and its versioned JSON definitions. No infrastructure. | Ingestion (#69) and rules (#70) done; alerts follow (#72) |
| `Monitoring.Api` | The host: the ingestion and query slices, rule evaluation on a durable local queue, the observation-types endpoint, `MonitoringDbContext` and its migrations, messaging and telemetry. | Ingestion (#69) and rule evaluation (#70) done |
| `Monitoring.Contracts` | `ObservationRecorded` (see [Integration events](#integration-events)). The only project other contexts may reference. | Done for #69; alert events follow (#70, #72) |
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
stays in mg/dL, as in the legacy service and the rule catalog.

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

**No case lookup.** Monitoring has no copy of the caseload until the projection of active cases (#71), so a reading for
a case id the context has never heard of is stored like any other. #71 decides what to do with readings of unknown or
closed cases.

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

Body weight has no threshold rule: an absolute weight says nothing on its own (TE-17); its rule is the trend.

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
    RuleCatalog.Evaluate --> IRuleHitHandler (the port #72 implements)
```

- **Durable hand-off.** `RuleEvaluationQueue` stages one `EvaluateObservationRules` (the request's observation ids)
  through the same Wolverine EF Core outbox as `observation-recorded`, in the same transaction as the observations: a
  stored observation is always evaluated, and a refused request or a replay stages nothing. After the commit Wolverine
  runs the handler on the local queue `rule-evaluation`, whose inbox is durable (`wolverine_incoming_envelopes`); no
  broker is involved. If the process stops first, the durability agent runs the message again.
- **Failure and retry.** The handler follows the messaging building block's error policy: retried in process after
  200 ms and 1 s, then moved to `wolverine_dead_letters`, which the dead-letter monitor counts. The handler runs in one
  transaction with the inbox, so what #72's port writes commits with the handled message. A retry evaluates again and
  may hand the same hits to the port again: the port must be idempotent.
- **Latency.** The rules never run inside the request, so the ingestion budget holds (500 readings in under a second,
  `RecordObservationBatchTests`); `RuleEvaluationTests.Record_DoesNotWaitForTheRules` holds the port and shows that the
  request answers anyway.

### The port to alerts (#72)

`Features/EvaluateRules/IRuleHitHandler` receives the hits of one evaluation: `HandleAsync(IReadOnlyList<RuleHit>)`.
A `RuleHit` carries the rule (`RuleReference`: id, version, kind), the severity, the observation type, the case id, the
anchor observation id, a title, a description (which contains the reading: PHI) and the evidence.

**Boundary.** #70 stops at the port. Its only implementation, `LoggingRuleHitHandler`, writes one structured log per
hit (rule id and version, severity, kind, code, case id, observation id, evidence observation ids; never the values,
title or description) and counts the hits in `carebridge.rule_hits.recorded`. It keeps nothing. The alert lifecycle
(open, acknowledge, resolve), de-duplication, suppression and the `AlertRaised` integration event are #72, which
replaces this implementation.

## API

`Monitoring.Api` serves `/api/v1/observations`, per case `/api/v1/cases/{caseId}/observations`, and the reference data
`/api/v1/observation-types`; through the BFF
the SPA calls them as `/api/monitoring/v1/...` (ADR-018). Every endpoint needs a token for the audience
`carebridge-monitoring` and a permission (`AuthorizationMatrixTests`, ADR-018 §4): coordinators and clinicians have
both, the operations manager and the auditor neither.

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

## Persistence

`MonitoringDbContext` on PostgreSQL 18 (database `monitoring-db`), with the CareBridge conventions: snake_case names,
enums as text, UTC timestamps, the `xmin` concurrency token and the audit columns. Table `observations`: `id`,
`case_id`, `code` (the LOINC code, mapped to `ObservationType` by a value converter that refuses a code the catalog
does not know), `value numeric(6,2)`, `unit`, `effective_at`, `source`, `recorded_at`, and `created_by`, the subject of
the token that recorded it. Two indexes serve the case's list and the per-type windows the rules engine will read:
`(case_id, effective_at desc, id desc)` and `(case_id, code, effective_at desc, id desc)`.

## Integration events

`Monitoring.Contracts` holds the events the context publishes; their JSON Schemas are in
[contracts/events](../../../contracts/events/README.md) and the rules they follow in the
[event contract policy](../../../docs/architecture/event-contract-policy.md).

| Event | Published when | Payload |
|---|---|---|
| `carebridge.monitoring.observation-recorded` v1 | Every stored observation, one per item of a batch | `observationId`, `caseId`, `observationCode` (LOINC), `effectiveAt`, `recordedAt` |

**PHI-minimized.** The event says that a reading of a kind was taken for a case, not what it was: the value and unit
stay in the context. Rule evaluation runs inside monitoring (ADR-014), so no other context needs the reading; audit and
insights record and count the fact, and a screen that shows the value reads it from this API through the BFF. The type
is the LOINC code rather than an enum, so a new observation type is an additive change of the code set, not a breaking
change of the contract. `Features/Shared/IntegrationEventMapper.cs` maps the domain events, dequeued before the commit,
so an event is published if and only if its observation is stored; a refused request or a replay publishes nothing.

`carebridge.observations.recorded` on the `CareBridge.Monitoring` meter counts stored observations by
`carebridge.observation.source` (`Manual`, `Device`); `carebridge.rule_hits.recorded` counts rule hits by
`carebridge.rule.kind` (`Threshold`, `Trend`) and `carebridge.rule_hit.severity`. Readings, cases and observations are
never a tag. The evaluation has its own span, `EvaluateObservationRules`, with the number of observations and of hits.

## Demo data

The migrator seeds a synthetic week of home readings into an empty database (`DemoObservationSeeder`, ADR-010), for
three of care-management's demo patients: heart failure (`PT-900001`: a morning weight, blood pressure and heart rate
morning and evening), COPD (`PT-900002`: SpO2 and heart rate) and type 2 diabetes (`PT-900004`: glucose before meals,
typed in by the coordinator). 98 readings, computed rather than random, so every run seeds the same series; the
heart-failure weight rises by 1.1 kg a day over the last three days, 2.2 kg within 48 hours on each of the last two,
which `trend.weight-gain` grades as high (`MigratorTests` evaluates the seeded weights). The running API does not
evaluate the seeded readings: they bypass ingestion, so no evaluation is queued for them.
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
  windows, baseline, ties, losses, evidence and the heart-failure week.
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
  the OpenAPI snapshot.
- **Integration tests** (`Monitoring.Integration.Tests`): the migrator on an empty database (migrations, message store,
  demo readings) and again on a migrated one, and the API connected to the Service Bus emulator: a reading delivers
  `observation-recorded` with the CloudEvents properties and without the value or unit, and the outbox drains.
- **Contract tests** (`tests/Contracts.Tests`): the schema, snapshot and PHI guard of `ObservationRecorded`.

## Wire it into the AppHost

`src/AppHost/CareBridge.AppHost/AppHost.cs`:

```csharp
// observation-recorded carries no reading, so only audit subscribes for now.
messaging.AddCareBridgeIntegrationEvent<Monitoring.Contracts.ObservationRecorded>("audit");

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
`azp`. `infra/azure` has the context's Container App, migration job, managed identities and role assignments, and the
topic in `messaging/messaging.bicep` (`scripts/ci/verify-azure-infra.sh --update` regenerates it).
