# CareBridge.BuildingBlocks.Api

The HTTP API building block for v2 contexts ([#41](https://github.com/artemsemdev/CareBridge/issues/41)).
The full guide is [docs/developer/api-conventions.md](../../../docs/developer/api-conventions.md).

| Area | Public API | Folder |
|---|---|---|
| Host wiring | `AddCareBridgeApi()`, `AddCareBridgeOpenApiDocument(name)`, `UseCareBridgeApi()`, `UseCareBridgeIdempotency()`, `CareBridgeApiOptions` (`CareBridge:Api`) | root |
| Endpoint groups and versioning | `IEndpointGroup`, `IEndpoint`, `MapApiVersion(n)`, `MapEndpointGroup<TGroup>()`, `MapEndpoint<TEndpoint>()`, `ApiVersioning` | `Endpoints/` |
| Errors | `ApiProblems.NotFound / Conflict / PreconditionFailed / UnprocessableContent / PreconditionRequired`; internal `ApiExceptionHandler` and ProblemDetails enricher (`traceId`, `instance`, JSON error keys) | `Errors/` |
| Validation | `[NotEmptyGuid]`; validation itself is the built-in `AddValidation()`, called by the context | `Validation/` |
| OpenAPI | OpenAPI 3.1 document and operation transformers (title, version, `Idempotency-Key`, `If-Match` and `ETag` headers) | `OpenApi/` |
| Pagination | `CursorPaginator`, `PageRequest<TKey>`, `PagedResponse<T>`, `CursorCodec`, `ICursorProtector` (`HmacCursorProtector`, `DataProtectionCursorProtector`), `InvalidPageRequestException` | `Pagination/` |
| Idempotency | `WithIdempotency(required)`, `IdempotencyMetadata`, `IIdempotencyStore`, `InMemoryIdempotencyStore`; a replay carries the first response's `ETag` | `Idempotency/` |
| Concurrency | `EntityTags.FromVersion / SetEntityTag / CheckIfMatch`, `IfMatchResult`, `WithEntityTag()`, `RequireIfMatch()` (`428` without `If-Match`); see the guide, section 9 | `Concurrency/` |

Dependencies: the ASP.NET Core shared framework, `Microsoft.AspNetCore.OpenApi` and `Scalar.AspNetCore`.
Like every building block it never references a context (`tests/Architecture.Tests`), and a context's `*.Domain`
project may not use it.

Tests: `tests/BuildingBlocks.Api.Tests` (component, property-based, OpenAPI snapshot) against the test host
`tests/BuildingBlocks.Api.SampleApi`.
