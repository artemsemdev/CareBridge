# src/BuildingBlocks

Shared v2 libraries that every bounded context may reference. Each block is named
`CareBridge.BuildingBlocks.<Block>` and lives in `src/BuildingBlocks/CareBridge.BuildingBlocks.<Block>/`.

A building block never depends on a context. Context `*.Domain` projects may not use the infrastructure blocks
(Api, Data, Messaging, Observability). `tests/Architecture.Tests` enforces both rules.

| Block | Purpose | Issue | Status |
|---|---|---|---|
| `CareBridge.BuildingBlocks.Data` | PostgreSQL 18 and EF Core 11 conventions, migration workers | [#38](https://github.com/artemsemdev/CareBridge/issues/38) | Planned |
| `CareBridge.BuildingBlocks.Messaging` | Wolverine, transactional outbox and inbox, retries, dead-lettering | [#39](https://github.com/artemsemdev/CareBridge/issues/39) | Planned |
| `CareBridge.BuildingBlocks.Contracts` | Integration event envelope, versioning and schema export | [#40](https://github.com/artemsemdev/CareBridge/issues/40) | Marker only: `IIntegrationEvent` |
| `CareBridge.BuildingBlocks.Api` | Endpoint groups, validation, ProblemDetails, OpenAPI, pagination, idempotency | [#41](https://github.com/artemsemdev/CareBridge/issues/41) | Planned |
| `CareBridge.BuildingBlocks.Observability` | OpenTelemetry logs, metrics and traces through messages | [#42](https://github.com/artemsemdev/CareBridge/issues/42) | Planned |

`CareBridge.BuildingBlocks.Contracts` exists now only so that context `*.Contracts` projects and the
architecture rules have a real shared project to point at. #40 turns it into the full contracts library.

See [docs/developer/solution-structure.md](../../docs/developer/solution-structure.md).
