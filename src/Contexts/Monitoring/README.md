# Monitoring

The monitoring bounded context ([ADR-014](../../../docs/decisions/014-right-sized-service-decomposition.md)): the
readings a patient's devices and care team record after discharge, and, from #70 to #72, the rules that turn them into
alerts. It will replace the v0.6 Observation Service and Care-Gap Engine. The context was scaffolded from the
`carebridge-context` template ([templates/carebridge-context](../../../templates/carebridge-context/README.md)) and
started with observation ingestion ([#69](https://github.com/artemsemdev/CareBridge/issues/69)).

| Project | What it holds | Status |
|---------|---------------|--------|
| `Monitoring.Domain` | The `Observation` aggregate and the coded observation catalog (`ObservationType`), with the unit, value and time rules. No infrastructure. | Ingestion done (#69); rules and alerts follow (#70, #72) |
| `Monitoring.Api` | The host: the ingestion and query slices, `MonitoringDbContext` and its migrations, messaging and telemetry. | Ingestion done (#69) |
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
└── Observations/   Observation, ObservationType (the catalog), Measurement, EffectiveTime, ObservationSource,
                    ObservationRecorded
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

## API

`Monitoring.Api` serves `/api/v1/observations` and, per case, `/api/v1/cases/{caseId}/observations`; through the BFF
the SPA calls them as `/api/monitoring/v1/...` (ADR-018). Every endpoint needs a token for the audience
`carebridge-monitoring` and a permission (`AuthorizationMatrixTests`, ADR-018 §4): coordinators and clinicians have
both, the operations manager and the auditor neither.

| Endpoint | Permission | What it does |
|---|---|---|
| `POST /api/v1/observations` | `observations.record` | Records one reading: `{ caseId, code, value, unit, effectiveAt, source }`, every field required. `201` with `Location` and the observation. `Idempotency-Key` is **required**: a repeat replays the first response, a different body with the same key is a `422`. |
| `POST /api/v1/observations:batch` | `observations.record` | `{ items: [...] }`, 1 to 500 readings of one case or several, all or nothing (see below). `200` with `{ items }`, the observations in request order. `Idempotency-Key` is required. |
| `GET /api/v1/observations/{id}` | `observations.read` | One observation. `404` when it does not exist. |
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

### Seam for the rules engine

Both record endpoints go through `Features/Shared/ObservationIngestion`: add the observations, map their domain events
to `observation-recorded` in the outbox, commit, count them in the metric. Rule evaluation (#70) is not part of
ingestion; its hand-off goes in `ObservationIngestion.RecordAsync`, before the commit, so that a stored observation is
always evaluated and one that was not stored never is.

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
`carebridge.observation.source` (`Manual`, `Device`). Readings are never a tag.

## Demo data

The migrator seeds a synthetic week of home readings into an empty database (`DemoObservationSeeder`, ADR-010), for
three of care-management's demo patients: heart failure (`PT-900001`: a morning weight, blood pressure and heart rate
morning and evening), COPD (`PT-900002`: SpO2 and heart rate) and type 2 diabetes (`PT-900004`: glucose before meals,
typed in by the coordinator). 98 readings, computed rather than random, so every run seeds the same series; the
heart-failure weight rises by more than 2 kg over the last three days, a pattern for the rules engine (#70) to find.
Each reading goes through `Observation.Record` with the same checks as the API. It does nothing when the table already
has an observation.

Monitoring cannot know the ids care-management gives its demo cases (they are generated at intake), so the readings use
fixed synthetic case ids that end in the patient reference's digits: `0190d000-0000-7000-8000-000000900001` for
`PT-900001`, and so on. They link to the demo caseload once the projection of active cases (#71) gives monitoring the
case ids.

## Tests

```bash
dotnet test tests/Monitoring.Domain.Tests
dotnet test tests/Monitoring.Api.Tests            # Docker for the [IntegrationFact] tests
dotnet test tests/Monitoring.Integration.Tests    # Docker: PostgreSQL and the Service Bus emulator
```

- **Unit tests**: every code, unit and range bound of the catalog, the unit, value, decimal-place and time rules, and
  the aggregate and its event.
- **Property-based tests** (CsCheck): a value is accepted exactly when it is in range with at most two decimals and the
  unit is the code's; anything else is refused on the right field; an effective time is accepted exactly inside its
  window and comes back in UTC at microsecond precision.
- **API tests** (`Monitoring.Api.Tests`): recording with every validation error (each implausible range, display units,
  unknown codes, future and stale times, several problems at once, missing fields, malformed JSON), idempotent replay
  and `422`, the creator in the audit column, the round trip of `POST` and `GET`; the batch with its all-or-nothing
  refusal keyed by item, its limits and its replay, and 500 readings in one transaction in under a second; pagination
  without overlap or gap, the code and time filters (also with an offset), the cursor scoped to the case; the events
  each request stages (none for a refused batch or a replay); the authorization matrix of every endpoint and persona,
  and the OpenAPI snapshot.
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
