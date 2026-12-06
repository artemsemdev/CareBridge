# The tamper-evident audit log

The audit context ([#84](https://github.com/artemsemdev/CareBridge/issues/84), `src/Contexts/Audit`) keeps one record of
every integration event the other contexts publish, and of every read of a patient's case that the BFF reports
([#85](https://github.com/artemsemdev/CareBridge/issues/85), section 7). A record cannot be changed or removed through the application or
its database login, and any change made with more rights than that (the database owner, a superuser, someone holding the
backups) is detected by a SHA-256 hash chain that anyone with `audit.verify` can check.

Two mechanisms, each covering what the other cannot:

| | Prevents | Detects | Does not cover |
|---|---|---|---|
| Append-only database role (section 2) | The API, and anyone with its credentials, changing or removing records | | The owner, a superuser, a restore of an old backup |
| Hash chain (sections 3 to 5) | | Any change to a record's stored fields, a removed or inserted record, a reordering | Removing the newest records, unless the last hash is kept elsewhere (section 5) |

All data is synthetic (ADR-010). The integration events are PHI-minimized by contract
([event-contract-policy.md](event-contract-policy.md)), so the payloads the log keeps carry identifiers and codes, not
clinical values.

## 1. What is recorded

The consumer (`Features/RecordEvents/AuditEventsHandler`) is one Wolverine handler for `IIntegrationEvent`: every topic
has an `audit` subscription (the AppHost declares it with `AddCareBridgeIntegrationEvent<T>(..., "audit")`), and the API
listens on all of them (`AuditedEvents`, which a test keeps equal to the committed event schemas: 21 event types today,
the contexts' 20 and the BFF's `carebridge.audit.patient-record-accessed`, section 7).
Each event becomes one `AuditRecord`:

| Field | From |
|---|---|
| `eventId` | the message id, which the producer's outbox sets to the event id; unique |
| `eventType`, `eventVersion`, `source` | the contract's CloudEvents type (`carebridge.<context>.<event>`), version and context |
| `occurredAt` | the CloudEvents `time` the producer's outbox stamped (`cloudEvents:time`), else the envelope's sent time |
| `subjectType`, `subjectId` | the aggregate the event is about: the event's `<subject>Id` field (`alert-raised` is about an `alert`) |
| `caseId` | the event's `caseId`, when it has one |
| `actorUserId` | a `*ByUserId` field (`task-completed.completedByUserId`), when the event names the user who acted; otherwise none. Roles are not recorded. |
| `traceId` | from the producer's W3C `traceparent`, so a record links to the trace that caused it |
| `payload` | the event's JSON (`jsonb`) |
| `sequence`, `recordedAt`, `previousHash`, `hash`, `hashVersion` | the chain (section 3) |

An event that cannot be audited (an empty id, no subject) breaks the producer's contract: it is dead-lettered at once
(`NonTransientMessageException`) and counted by the dead-letter monitor, never dropped silently. A redelivered event is
discarded by the durable inbox; an event with an id that is already in the log appends nothing; the unique index on
`event_id` rejects anything that slips past both. So every event has exactly one record.

## 2. Append-only at the database level

The migrator connects as the database owner; the API does not.

- The migration `AppendOnlyAuditRecords` creates the `NOLOGIN` group role `carebridge_audit_writer` and grants it
  `SELECT` and `INSERT` on `audit_records`, after `REVOKE ALL ... FROM PUBLIC`. No `UPDATE`, `DELETE`, `TRUNCATE`,
  `REFERENCES` or `TRIGGER`, and no ownership: it cannot `ALTER` or `DROP` the table either.
- The migrator's step `AppendOnlyRolesMigrationStep` runs after the migrations on every start (idempotent). It grants
  the writer role normal rights on Wolverine's message store (schema `wolverine`: the inbox and outbox tables, their
  sequences and functions), which the API reads and writes like any other context. Then, when it has a runtime password
  (`Audit:Database:RuntimePassword`), it creates the runtime login (`Audit:Database:RuntimeLogin`, default
  `carebridge_audit_api`, `LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS`) or resets its password, and makes it
  a member of the writer role, which is its only right. The password reaches PostgreSQL as a query parameter, never
  in the SQL text. The migrator fails (exit code 1) for a login name that is not a plain role name, or one that is a
  superuser, bypasses row security or is the migrator's own user (the owner): the API would not be append-only as that
  login.
- The API's health check `audit-append-only` asks PostgreSQL whether the connected role could update, delete or
  truncate `audit_records`. Healthy as the runtime login; **Degraded** as the owner, which the dashboard and the
  readiness probe show.

Locally (`aspire run`) the AppHost wires this up (`AuditDatabaseExtensions.WithAppendOnlyRuntimeLogin`): a generated
secret parameter `audit-db-runtime-password` (persisted in the AppHost's user secrets, never in a tracked file) goes to
the migrator as `Audit__Database__RuntimePassword`, and the API's `ConnectionStrings__audit-db` is replaced with one for
`carebridge_audit_api`. The integration tests do the same with a login and password generated per test database.

The tests prove it against PostgreSQL 18 (`tests/Audit.Integration.Tests/Persistence`): as the runtime login, `UPDATE`,
`DELETE`, `TRUNCATE`, `ALTER TABLE` and `DROP TABLE` fail with `42501 insufficient_privilege` and the rows are unchanged,
while `SELECT` and `INSERT` work.

### In Azure

The generated Bicep makes each API's managed identity a Microsoft Entra administrator of the Flexible Server (Aspire's
`<context>-roles-postgres` module), and the migrator runs as an identity of its own that is also an administrator. In
that deployment the audit API could still change records; only the hash chain would show it. The Azure equivalent of
the runtime login, not generated by the AppHost today, is:

1. Do not make the audit API's identity an Entra administrator (remove its `audit-roles-postgres` module, or replace it).
2. As an Entra administrator (the migrator's identity or the operators' group), map the API's identity to a database
   principal that is not an administrator: `SELECT * FROM pgaadauth_create_principal_with_oid('<identity name>',
   '<object id>', 'service', false, false);` in the `postgres` database.
3. In the `audit` database: `GRANT carebridge_audit_writer TO "<identity name>";`.

The migrator's step could run steps 2 and 3 given the identity's name and object id (both Bicep outputs); that is left
open until the project is deployed for real, which it is not ([azure.md](../deployment/azure.md#a-reference-not-a-deployment)).

## 3. The hash chain

Each record stores the previous record's hash and its own:

```
hash(n) = lowercase hex SHA-256( UTF-8( canonical form v1 of record n, including previousHash = hash(n - 1) ) )
hash(0) = 64 zeros (genesis)
```

The canonical form (`AuditRecordHash`, version 1) is a JSON object without whitespace with every stored field in ordinal
key order: `actorUserId`, `caseId`, `eventId`, `eventType`, `eventVersion`, `hashVersion`, `occurredAt`, `payload`,
`previousHash`, `recordId`, `recordedAt`, `sequence`, `source`, `subjectId`, `subjectType`, `traceId`. Absent values are
`null`, uuids lowercase with hyphens, instants `yyyy-MM-ddTHH:mm:ss.ffffffZ` (microseconds, PostgreSQL's precision; the
API's clock is truncated to it before a record is hashed), and the payload is embedded as canonical JSON (keys sorted
ordinally at every level, numbers in shortest round-trip form), because `jsonb` returns it in its own layout. A golden
test pins the form; changing it means a new `hashVersion`, and the verifier keeps computing every version that is
stored.

**Serialized appends.** `AuditAppender` runs in the handler's transaction (Wolverine's transactional middleware, which
also commits the inbox entry): it takes `pg_advisory_xact_lock(0x41756469744C6F67)` ("AuditLog"), skips an event id that
is in the log, reads the head (highest sequence) and adds record `head + 1`. The lock is held until the transaction
commits or rolls back, so the next append, on any listener of any API replica, reads a head that includes this record.
The unique indexes on `sequence` and `event_id` are the last line of defense: two appends racing without the lock would
fail instead of forking the chain. Tests append 100 records concurrently (and 50 appends against 50 queries) and find
one chain, sequences 1 to 100 without a gap, intact.

## 4. Verification

`GET /api/v1/audit-records:verify` (BFF: `/api/audit/v1/audit-records:verify`, permission `audit.verify`) streams the
records in sequence order through `ChainVerifier` and answers `200` either way:

```json
{ "status": "intact", "recordCount": 1204, "lastSequence": 1204, "lastHash": "9f86d0…", "brokenAt": null, "verifiedAt": "…" }
{ "status": "broken", "recordCount": 41, "lastSequence": 41, "lastHash": "…",
  "brokenAt": { "sequence": 42, "reason": "hashMismatch", "explanation": "…" }, "verifiedAt": "…" }
```

It stops at the first broken link, with what it verified up to there:

| `reason` | Meaning |
|---|---|
| `sequenceGap` | the next sequence number is missing: a record was removed (or sequence numbers rewritten) |
| `previousHashMismatch` | the record does not link to the one before: the one before was replaced, including with a recomputed hash |
| `hashMismatch` | the record's stored fields no longer hash to its hash: it was changed in place |
| `unknownHashVersion` | the record claims a canonical form this verifier does not know |

A broken chain is logged as a warning and counted (`carebridge.audit_chain.verifications` with
`carebridge.audit_chain.outcome=broken`). The tests
alter a log as its owner and check the answer: a payload, time or actor changed (`hashMismatch` at that record), a
record deleted (`sequenceGap`), a record rewritten with a recomputed hash (`previousHashMismatch` at the next one), a
hash or hash version changed.

## 5. What the chain cannot show: the newest records

Removing the last records leaves a shorter chain that verifies. Keep the verification's `lastSequence` and `lastHash`
somewhere the database owner cannot write (a ticket, a signed message, an immutable blob): a later verification with a
smaller `lastSequence`, or a different hash at that sequence, shows the loss. A scheduled anchor to immutable storage
(Azure Blob Storage with a time-based retention policy) would automate this; it is not built (the project runs no
scheduled jobs).

## 6. API

All through the BFF under `/api/audit/v1/...` (ADR-018 §4, `RolePermissions`):

| Endpoint | Permission | Personas | Answers |
|---|---|---|---|
| `GET /audit-records` | `audit.read` | Omar (OpsManager), Ava (Auditor) | 200 page of summaries without the payload, newest first (`occurredAt` desc, then `sequence` desc); filters `caseId`, `actorId`, `eventType`, `subjectType`, `subjectId`, `from`, `to` (inclusive); cursor pagination, `pageSize` 1 to 100; 400 for an invalid filter, page size or cursor |
| `GET /audit-records/{id}` | `audit.read` | Omar, Ava | 200 the record with its payload and hashes; 404 |
| `GET /audit-records:verify` | `audit.verify` | Ava | 200 with the chain's status (section 4) |
| `GET /audit-records:export?caseId=` | `audit.export` | Ava | 200 `text/csv` attachment `audit-trail-<caseId>.csv`, the case's records in sequence order, streamed, with the payload and hashes; cells that start with `=`, `+`, `-`, `@`, tab or carriage return are prefixed with `'` against formula injection; 400 without a valid `caseId` |

Cora and Dr. Lee get 403 on all of them; anonymous calls 401. Every endpoint has a row in the authorization matrix
(`tests/Audit.Api.Tests/Security/AuthorizationMatrixTests.cs`) and the contract is `contracts/openapi/audit.v1.json`.

An access record (section 7) is found like any other: `GET /api/audit/v1/audit-records?caseId=<case>&eventType=carebridge.audit.patient-record-accessed`
lists who read the case, and `actorId=<user id>` what one user read.

## 7. Access auditing: who read which case

Writes are audited through the contexts' integration events; reads change nothing, so no context publishes an event
for them. The BFF, which every browser read passes through, reports them instead
([#85](https://github.com/artemsemdev/CareBridge/issues/85), `src/Bff/CareBridge.Bff/AccessAudit`): after it has
proxied a case-scoped read, it publishes `PatientRecordAccessed` (`Audit.Contracts`, topic
`carebridge.audit.patient-record-accessed.v1`), which the audit context records through its `audit` subscription like
any other event.

### The rule

A read is audited when all of these hold:

- it is a `GET` of one of the routes below, with a valid case id (not the empty GUID) in its path, its `caseId`
  filter, or for a FHIR search its `patient:identifier` (`https://carebridge.example/fhir/sid/case|{caseId}`);
- the API answered `2xx`: a refused (`401`, `403`), missing (`404`) or failed (`5xx`) read showed nothing;
- the user is signed in (the BFF's session; an anonymous request never reaches an API).

| Route (BFF) | Case id in |
|---|---|
| `/api/care-management/v1/cases/{caseId}` | path |
| `/api/care-management/v1/cases/{caseId}/care-plan` | path |
| `/api/monitoring/v1/cases/{caseId}/observations` | path |
| `/api/monitoring/v1/alerts`, `/api/monitoring/v1/alerts:summarize` | `caseId` query |
| `/api/coordination/v1/tasks`, `/api/coordination/v1/tasks:summarize`, `/api/coordination/v1/appointments` | `caseId` query |
| `/api/insights/v1/insights/cases/{caseId}/timeline` | path |
| `/fhir/r4/CarePlan`, `/fhir/r4/Task`, `/fhir/r4/Observation` (the FHIR export's searches, #115) | `patient:identifier` query |

`tests/Bff.Tests` (`AuditedReadsTests`) checks the table against the committed OpenAPI documents in both directions:
every route in it exists, and every `GET` of a context API with a case in its path or a `caseId` query parameter is in
it, so a new case-scoped read fails the build until it is audited or deliberately excluded. A list filtered on several
cases (`?caseId=a&caseId=b`) is an access to each of them. Matching follows ASP.NET Core routing, so the spelling of a
URL (upper case, `//`, a trailing `/`, a GUID without hyphens, `CASEID=`) does not avoid it. The FHIR searches are
not in the OpenAPI documents; the same tests check that every exported type of the BFF's FHIR route table is audited.

**Not audited:**

- Lists without a case: the case list, the work queue, the alert queue. They show many patients' summaries at once and
  are not audited per item; a user who opens one of the cases is audited then.
- A read of one item by its own id (a task, an alert, an observation, and the FHIR reads `CarePlan/{id}`, `Task/{id}`
  and `Observation/{id}`): the BFF does not know its case without reading the response body, which it does not do.
  For a care plan this is a gap the REST API does not have, since its only care-plan read is under the case's path
  ([threat model](../security/threat-model.md), T-E12-9).
- The audit API itself: its records carry ids and codes, and an auditor reading them is not reading a patient record.
- Writes: the contexts' own events audit them (`case-opened`, `task-completed`, ...).

### Aggregation: one record per user, case and five minutes

Opening a case page reads the case, its plan, its observations, alerts, tasks, appointments and timeline, and the SPA
re-reads them as the user works. Auditing each request would give the log dozens of records per visit and say nothing
more. The BFF keeps, per signed-in user and case, the time of the last access it published (`AccessWindow`), and
publishes again only when the window has passed: **one record per (user, case) per 5 minutes**. The record names the
route of the first read in the window. Another user's read of the same case is that user's own record.

The window is `Bff:AccessAudit:Window` (default `00:05:00`, at most one hour; `00:00:00` records every read). It is kept
in the BFF's memory, per replica: the BFF runs one replica today (SignalR, ADR-020); with more, a user switched between
replicas within the window gets one record per replica, which is more records, never fewer.

### The event

| Field | Value |
|---|---|
| `caseId` | the case read |
| `accessedByUserId` | the reader's user id: the token's `sub` through `SubjectUserIds.FromSubject`, the same id every other event carries for the user. Never a name or an e-mail. |
| `routeKey` | the route template, `/api/care-management/v1/cases/{caseId}`, or for a filtered list the template and the filter, `/api/coordination/v1/tasks?caseId={caseId}`, or for a FHIR search `/fhir/r4/CarePlan?patient:identifier={caseId}`. Never the URL as sent: no ids, no other query parameters. |
| `purposeCode` | why the user reads, from the role (HL7 v3 PurposeOfUse): `treatment` (TREAT) for the care coordinator and the clinician, `operations` (HOPERAT) for the operations manager, otherwise `unspecified` |
| `accessedAt` | when the BFF saw the read complete |

The audit record is about the `case` (`subjectType`, `subjectId` and `caseId` are the case id), its actor is the reader
(`accessedByUserId`, section 1) and its `traceId` is the read's trace. There is no PHI in the event, the log or the BFF's
logs: ids, a route template and a code.

On the wire the message looks like a Wolverine outbox's (`AccessEvent.ToServiceBusMessage`): the message id is the
event id (a UUIDv7), the subject the message type, the CloudEvents application properties (`cloudEvents:type`,
`source` = `/carebridge/audit`, `dataversion`, `time`) and the read's `traceparent`. `tests/Bff.Tests`
(`AccessEventWireFormatTests`) compares the BFF's own copy of the contract with `Audit.Contracts` field by field, since
the BFF may not reference a context's projects (architecture rules).

### Delivery, and its limits

The BFF has no Wolverine and no outbox (ADR-020). The request path only hands the event to a bounded in-memory queue
(`Bff:AccessAudit:QueueCapacity`, default 10,000) and returns; a background service sends it in batches to Service Bus,
retrying with back-off (1 s doubling to 30 s) while Service Bus is unavailable, and flushes for up to five seconds when
the BFF stops. The counter `carebridge.bff.access_audit.events` (`carebridge.access_audit.outcome` = `published`,
`aggregated`, `dropped`, `failed`) shows what happened; a warning is logged at most once a minute while events are
dropped.

So access auditing is best-effort, unlike the contexts' events:

- Events in the queue are lost if the BFF process crashes or is killed, and dropped when the queue is full (Service Bus
  down long enough for 10,000 accesses to pile up). The read itself is never refused for it. An outbox in the BFF's
  session store would close this gap; it is not built.
- Without `ConnectionStrings:messaging` (a BFF run on its own) access auditing is off, with a warning at start-up.
- The BFF holds `Azure Service Bus Data Sender` on the whole namespace (generated Bicep,
  `bff-roles-messaging`), because Aspire assigns roles at namespace scope; it only ever creates a sender for the
  access topic. Narrowing the role to that topic means editing the generated module.
- Reads that do not go through the BFF (a service calling an API with its own token) are not audited; no such caller
  reads patient case data today.
- Locally, the Service Bus emulator accepts at most 10 connections to its namespace, fewer than the AppHost opens (each
  context's Wolverine transport and its dead-letter monitor, and the BFF's one shared client). Whichever client
  connects last is refused (`ConnectionsQuotaExceeded`) and retries; when that is the BFF, access events wait in its
  queue and live pushes stop until a connection frees up. Azure's limit (5,000) does not bite.
