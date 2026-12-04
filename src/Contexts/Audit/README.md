# Audit

The audit bounded context ([ADR-014](../../../docs/decisions/014-right-sized-service-decomposition.md)): a
tamper-evident log of every integration event ([#84](https://github.com/artemsemdev/CareBridge/issues/84)), and of who
read which patient case ([#85](https://github.com/artemsemdev/CareBridge/issues/85)). It reads
every topic from its own `audit` subscription, appends one record per event to an append-only PostgreSQL table, links
the records with a SHA-256 hash chain, and serves them to the Ops Manager and the Compliance Auditor: a filtered list,
one record with its payload, the chain's verification and a CSV export of a case's trail. The design, including what
the database role prevents, what the chain detects and what neither covers, is in
[docs/architecture/audit-log.md](../../../docs/architecture/audit-log.md). The context was scaffolded from the
`carebridge-context` template ([templates/carebridge-context](../../../templates/carebridge-context/README.md)).

| Project | What it holds | Status |
|---------|---------------|--------|
| `Audit.Domain` | `AuditEntry` (an event read for the log: subject, case, actor, trace), `AuditRecord` (an entry on the chain), the canonical form and hash (`Chain/AuditRecordHash`, `CanonicalJson`), `ChainVerifier`, `AuditRecordFilter`. No infrastructure. | Done (#84) |
| `Audit.Api` | The host: the consumer of every event (`Features/RecordEvents`), the appender that serializes the chain, the query, verification and export endpoints, `AuditDbContext` and its migrations (with the append-only grants), the append-only health check, messaging and telemetry. | Done (#84) |
| `Audit.Contracts` | `PatientRecordAccessed`: a user read a patient's case. The BFF publishes it, only audit consumes it (audit-log.md, section 7). Audit itself publishes nothing. | Done (#85) |
| `Audit.Migrator` | Applies the migrations, creates Wolverine's message store, grants the writer role its rights on it and creates the runtime login (`AppendOnlyRolesMigrationStep`). No seed: records come from events. Runs before the API. | Done (#84) |

## What is recorded

One record per integration event, of any of the 21 event types published today, the contexts' 20 and the BFF's
`patient-record-accessed` (`AuditedEvents`, which a test keeps equal to `contracts/events`): the event id (unique), type, version and source context; when it occurred (the
CloudEvents `time`); the aggregate it is about (`subjectType`, `subjectId`); its case; the user who acted, when the event
names one (a `*ByUserId` field); the producer's trace id; the event's JSON as the payload; and the chain fields. An event
the log cannot hold is dead-lettered, never dropped. A redelivery or a copy with a known event id appends nothing.

An access record is about the case, with the reader as its actor: `GET /audit-records?caseId=<case>&eventType=carebridge.audit.patient-record-accessed`
lists who read a case, at most once per user and five minutes, with the route template and the purpose in the payload.

## API

Through the BFF under `/api/audit/v1/...`:

| Endpoint | Permission (personas) | Behavior |
|---|---|---|
| `GET /audit-records` | `audit.read` (Omar, Ava) | Summaries without the payload, newest first; filters `caseId`, `actorId`, `eventType`, `subjectType`, `subjectId`, `from`, `to`; cursor-paged (`pageSize` 1 to 100) |
| `GET /audit-records/{id}` | `audit.read` (Omar, Ava) | One record with its payload and hashes; 404 |
| `GET /audit-records:verify` | `audit.verify` (Ava) | Streams the chain through the verifier: `intact` with the record count and last hash, or `broken` with the first broken link and why; 200 either way |
| `GET /audit-records:export?caseId=` | `audit.export` (Ava) | The case's records in sequence order as a streamed CSV attachment, guarded against formula injection |

The permissions follow `RolePermissions` (ADR-018 §4): the Ops Manager reads the log, and only the Compliance Auditor
verifies and exports it.

## Append-only

The migrator connects as the owner. The API connects as `carebridge_audit_api`, a member of `carebridge_audit_writer`
only: `SELECT` and `INSERT` on `audit_records`, normal rights on Wolverine's tables. PostgreSQL refuses it `UPDATE`,
`DELETE`, `TRUNCATE`, `ALTER` and `DROP`. The health check `audit-append-only` is Degraded when the API's role could
change records. Locally the AppHost generates the login's password (`audit-db-runtime-password`, in the AppHost's user
secrets). In Azure the API's managed identity is still a PostgreSQL Entra administrator; audit-log.md, section 2,
describes the equivalent there.

## Tests

```bash
dotnet test tests/Audit.Domain.Tests
dotnet test tests/Audit.Api.Tests                 # Docker for the [IntegrationFact] tests
dotnet test tests/Audit.Integration.Tests         # Docker: PostgreSQL and the Service Bus emulator
```

- **Unit and property tests** (`Audit.Domain.Tests`): reading every event type into an entry, the filter's validation,
  the canonical JSON and a golden canonical form, the verifier on every kind of break; CsCheck properties (any chain
  verifies, any single change breaks it at that record, canonical JSON is stable under key order and layout); the 19
  cases of `audit/audit-event-mapper` through their `v2` blocks.
- **API tests** (`Audit.Api.Tests`): the consumer through Wolverine for every event type, refusals and idempotency; the
  list filters and pagination, one record, verification, export; the authorization matrix, its completeness, and the
  OpenAPI snapshot `contracts/openapi/audit.v1.json`.
- **Integration tests** (`Audit.Integration.Tests`): the migrator (message store, writer role, runtime login, a second
  run, refused logins); the runtime login refused every change; tampering as the owner and the broken link the
  verification points at; a fresh host on the same database; events from the emulator with their time and trace, copies
  on two topics audited once, many events at once forming one chain; the 18 cases of `audit/in-memory-audit-store` on
  the store (100 concurrent appends among them) and the 7 cases of `audit/audit-event-handler` through the emulator.

## Wire it into the AppHost

`src/AppHost/CareBridge.AppHost/AppHost.cs`:

```csharp
var audit = builder.AddCareBridgeContext(
        "audit",
        apiProjectPath: "../../Contexts/Audit/Audit.Api/Audit.Api.csproj",
        migratorProjectPath: "../../Contexts/Audit/Audit.Migrator/Audit.Migrator.csproj",
        postgres)
    .WithCareBridgeMessaging(messaging)
    .WithCareBridgeIdentity(identity)   // audience carebridge-audit; in Azure, parameter audit-api-client-id
    .WithAppendOnlyRuntimeLogin(postgres);

bff.WithContextRoute(audit.Api);        // /api/audit/... through the BFF
```

Every `AddCareBridgeIntegrationEvent<T>` in the AppHost names the `audit` subscription. A new event type needs it there,
and `AuditedEvents` picks the type up from the contract assemblies the API references (add the new context's
`*.Contracts` project to `Audit.Api.csproj`). In Azure the API accepts tokens with its own app registration's client ID
in `aud` (parameter `audit-api-client-id`, `CAREBRIDGE_AUDIT_API_CLIENT_ID` for `scripts/azure/deploy.sh`);
`scripts/ci/verify-azure-infra.sh --update` regenerates `infra/azure`.

## Change the model

```bash
dotnet ef migrations add <Name> \
  --project src/Contexts/Audit/Audit.Api \
  --output-dir Infrastructure/Persistence/Migrations
```

`HostWiringTests.Migrations_MatchTheModel` fails until you do. A new table needs its own grants to
`carebridge_audit_writer` in the migration. A change to what the hash covers is a new `AuditRecordHash.Version`: stored
records keep theirs.
