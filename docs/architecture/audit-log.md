# The tamper-evident audit log

The audit context ([#84](https://github.com/artemsemdev/CareBridge/issues/84), `src/Contexts/Audit`) keeps one record of
every integration event the other contexts publish. A record cannot be changed or removed through the application or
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
listens on all of them (`AuditedEvents`, which a test keeps equal to the committed event schemas: 20 event types today).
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
