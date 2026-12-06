# src/BuildingBlocks

Shared v2 libraries that every bounded context may reference. Each block is named
`CareBridge.BuildingBlocks.<Block>` and lives in `src/BuildingBlocks/CareBridge.BuildingBlocks.<Block>/`.

A building block never depends on a context. The BFF (`src/Bff`, [#49](https://github.com/artemsemdev/CareBridge/issues/49)) is
not a context: it may reference the building blocks and ServiceDefaults only. Context `*.Domain` projects may not use the infrastructure blocks
(Api, Data, Fhir, Messaging, Observability, Security). `tests/Architecture.Tests` enforces both rules.

| Block | Purpose | Issue | Status |
|---|---|---|---|
| `CareBridge.BuildingBlocks.Data` | PostgreSQL 18 and EF Core 11 conventions, migration workers | [#38](https://github.com/artemsemdev/CareBridge/issues/38) | Done: `AddCareBridgeDbContext`, `ApplyCareBridgeConventions`, `MigrationWorker`, `ISeeder`; see [data-access.md](../../docs/developer/data-access.md) |
| `CareBridge.BuildingBlocks.Messaging` | Wolverine, transactional outbox and inbox, retries, dead-lettering | [#39](https://github.com/artemsemdev/CareBridge/issues/39) | Done: `AddCareBridgeMessaging`, `IIntegrationEventPublisher`, `IUnitOfWork`, `MapCareBridgeMessageStorage`, `AddMessageStore`, dead-letter monitor; see [messaging.md](../../docs/developer/messaging.md) |
| `CareBridge.BuildingBlocks.Contracts` | `IIntegrationEvent`, the `[IntegrationEvent(type, version)]` wire identity, the CloudEvents envelope and the JSON wire format. Plain .NET, no infrastructure. | [#40](https://github.com/artemsemdev/CareBridge/issues/40) | Done |
| `CareBridge.BuildingBlocks.Api` | Endpoint groups, `/api/v{n}` versioning, validation, ProblemDetails, OpenAPI + Scalar, cursor pagination, `Idempotency-Key` ([guide](../../docs/developer/api-conventions.md)) | [#41](https://github.com/artemsemdev/CareBridge/issues/41) | Done |
| `CareBridge.BuildingBlocks.Observability` | OpenTelemetry logs, metrics and traces | [#42](https://github.com/artemsemdev/CareBridge/issues/42) | Done: `CareBridgeTelemetry` (`CareBridge.*` names), `MetricConventions`, `CreateCareBridgeMeter`, `CreateCareBridgeCounter`, `MetricTagKey`; ServiceDefaults registers the sources and meters; see [observability.md](../../docs/developer/observability.md) |
| `CareBridge.BuildingBlocks.Security` | Zero-trust JWT validation of every request, the ADR-018 permissions and role matrix, one authorization policy per permission, deny by default, `RequirePermission`, `ICurrentActor` | [#50](https://github.com/artemsemdev/CareBridge/issues/50) | Done: `AddCareBridgeSecurity`, `UseCareBridgeSecurity`, `Permissions`, `Roles`, `RolePermissions`; see [README](CareBridge.BuildingBlocks.Security/README.md) and [security.md](../../docs/developer/security.md) |
| `CareBridge.BuildingBlocks.Fhir` | The FHIR R4 facade's shared plumbing on the Firely SDK: FHIR JSON, `OperationOutcome` errors under `/fhir/r4`, and the read-only export (the exported types, `MapFhirExport<TSource>`, the search by the patient of a case and its `searchset` Bundle) | [#114](https://github.com/artemsemdev/CareBridge/issues/114), [#115](https://github.com/artemsemdev/CareBridge/issues/115) | Done: `AddCareBridgeFhir`, `MapCareBridgeFhir`, `MapFhirExport`, `FhirExports`; see [README](CareBridge.BuildingBlocks.Fhir/README.md) and [ADR-022](../../docs/decisions/022-fhir-r4-facade-with-the-firely-sdk.md) |
| `CareBridge.BuildingBlocks.Testing` | Test harness for test projects only: container (PostgreSQL, Service Bus emulator) and Aspire fixtures, time, builders, personas, test tokens and the authorization-matrix kit, polling, acceptance catalogs, and real-Keycloak sign-in (`Identity/OidcLoginClient`, which drives the login form with the authorization code flow and PKCE, and `Identity/JwtClaims`, moved from `tests/Identity.Integration.Tests` for the BFF tests) | [#43](https://github.com/artemsemdev/CareBridge/issues/43), [#42](https://github.com/artemsemdev/CareBridge/issues/42), [#50](https://github.com/artemsemdev/CareBridge/issues/50), [#49](https://github.com/artemsemdev/CareBridge/issues/49) | Done ([how to write tests](../../docs/testing/how-to-write-tests.md)) |

`CareBridge.BuildingBlocks.Contracts` is the only block a context `*.Contracts` project may reference. Its rules
(naming, versioning, PHI minimization) and the contract tests that enforce them are described in
[docs/architecture/event-contract-policy.md](../../docs/architecture/event-contract-policy.md).

See [docs/developer/solution-structure.md](../../docs/developer/solution-structure.md).
