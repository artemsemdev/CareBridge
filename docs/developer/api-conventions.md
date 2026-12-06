# API Conventions

**Document type:** Developer guide
**Last updated:** 2026-12-06

This guide describes the HTTP API conventions every v2 context follows and the building block that implements
them, `CareBridge.BuildingBlocks.Api` ([#41](https://github.com/artemsemdev/CareBridge/issues/41)). It covers
endpoint groups, URL versioning, validation, RFC 9457 ProblemDetails, OpenAPI with Scalar, cursor pagination, the
`Idempotency-Key` header, and entity tags with `If-Match`. The `carebridge-context` template uses all of it except
entity tags, which a context adds for its first mutable resource
(see [solution-structure.md](solution-structure.md), section 4).

---

## 1. Wiring a context

```csharp
var builder = WebApplication.CreateBuilder(args);

builder.AddCareBridgeApi();          // ProblemDetails, exception handler, OpenAPI "v1", pagination, idempotency store
builder.Services.AddValidation();    // must be called in the context's own assembly (see section 4)
builder.AddCareBridgeSecurity();     // JWT validation and permission policies (docs/developer/security.md)

var app = builder.Build();

app.UseCareBridgeApi();              // exception handler, status-code pages, /openapi + /scalar in Development
app.UseCareBridgeSecurity();         // UseAuthentication(), UseAuthorization()
app.UseCareBridgeIdempotency();      // after authorization, before the endpoints
app.MapFeatures();                   // MapApiVersion(1).MapEndpointGroup<...>()
app.Run();
```

| Call | Registers or adds |
|---|---|
| `AddCareBridgeApi(configure?)` | `CareBridgeApiOptions` bound from `CareBridge:Api` (validated on start), `AddProblemDetails` with the CareBridge enricher, `ApiExceptionHandler`, the OpenAPI 3.1 document `v1`, `TimeProvider`, Data Protection, `CursorCodec`, `CursorPaginator`, `InMemoryIdempotencyStore` |
| `AddCareBridgeOpenApiDocument("v2")` | One more OpenAPI document, for a `MapApiVersion(2)` group |
| `UseCareBridgeApi()` | `UseExceptionHandler()`, `UseStatusCodePages()`; in Development only, `MapOpenApi()` and `MapScalarApiReference()` |
| `UseCareBridgeIdempotency()` | The `Idempotency-Key` middleware (section 8) |

## 2. Endpoint groups and vertical slices

A context's `Features/` folder has one folder per use case (endpoint, handler, validator). Two interfaces with
static abstract members connect the slices to the routing conventions without reflection or assembly scanning:

```csharp
internal sealed class ExampleItemsEndpointGroup : IEndpointGroup
{
    public static string RoutePrefix => "/example-items";
    public static string Tag => "ExampleItems";

    public static void MapEndpoints(RouteGroupBuilder group)
    {
        group.MapEndpoint<OpenExampleItemEndpoint>();
        group.MapEndpoint<GetExampleItemEndpoint>();
    }
}

internal sealed class OpenExampleItemEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPost("/", Handle).WithName("OpenExampleItem").ProducesValidationProblem().WithIdempotency();

    private static Created<OpenExampleItemResponse> Handle(OpenExampleItemRequest request, OpenExampleItemHandler handler) => ...;
}

// FeatureRegistration.MapFeatures
app.MapApiVersion(1).MapEndpointGroup<ExampleItemsEndpointGroup>();
```

`MapEndpointGroup<TGroup>()` creates the route group, applies the tag and declares the default `500` ProblemDetails
response for every endpoint in it. Each slice declares its own other responses (`ProducesValidationProblem()`,
`ProducesProblem(404)`, typed `Results<...>`), so the OpenAPI document is complete.

**Authorization (ADR-018, #50).** Every endpoint declares exactly one permission, next to its route in `MapEndpoints`:
`group.MapEndpoint<OpenCaseEndpoint>().RequirePermission(Permissions.Cases.Write)`. The fallback policy denies
anonymous callers, and the context's authorization-matrix tests fail for an endpoint without a permission or a matrix
row. See [security.md](security.md).

## 3. Versioning: `/api/v{n}` route groups

URL-segment versioning uses plain route-group prefixes: `MapApiVersion(n)` maps the `/api/v{n}` group and sets its
endpoint group name to `v{n}`, which is also the name of its OpenAPI document. A breaking change adds a
`MapApiVersion(2)` group with the changed slices and `AddCareBridgeOpenApiDocument("v2")`; `v1` keeps working until
its clients have moved. Anything outside a known version (for example `/widgets/1` or `/api/v3/...`) is a `404`
problem.

**Why not `Asp.Versioning.Http`?** It was evaluated and not adopted:

- Its latest release (10.2.3, checked on nuget.org on 2026-12-02) targets `net10.0` only. It has no `net11.0` build.
- CareBridge needs only one versioning style, the URL segment. Header, query and media-type versioning, version
  negotiation and the "sunset" policies are features the library adds that nobody here uses.
- Route groups and `WithGroupName` already drive the built-in OpenAPI per-version documents, with no extra package.

If the APIs later need deprecation headers or several versioning styles, adopting `Asp.Versioning.Http` is a local
change: `MapApiVersion` is the only place that builds the version groups.

## 4. Validation

Validation uses the built-in Minimal API validation (`Microsoft.Extensions.Validation`, .NET 10+), not
hand-written if-chains:

- **DataAnnotations** on request records and parameters: `[Required]`, `[StringLength]`, `[Range]`, and
  `[NotEmptyGuid]` from this block for identifiers.
- **`IValidatableObject`** for rules that span properties. The template keeps these in the feature's
  `<Feature>Validator.cs` as the other half of a `partial record`.
- **Async rules (.NET 11):** derive from `AsyncValidationAttribute` (implement `IsValidAsync`) or implement
  `IAsyncValidatableObject`. Minimal APIs always take the async path. Resolve services through
  `validationContext.GetService(...)`. The test host's `[UniqueWidgetCode]` is a working example.

`builder.Services.AddValidation()` must be called in the context's own `Program.cs`. The validation source
generator only discovers the endpoint parameter types of the assembly that calls `AddValidation`, so the building
block cannot call it on the context's behalf.

A failure is a `400` RFC 9457 validation problem written through `IProblemDetailsService`. Error keys are converted
to JSON names with the app's naming policy (`Title` becomes `title`, `Items[0].Name` becomes `items[0].name`).
`[JsonPropertyName]` overrides are not applied to keys.

## 5. ProblemDetails for every error

| Status | Source | How |
|---|---|---|
| `400` validation | Built-in validation, `[NotEmptyGuid]`, invalid cursor or page size, bad `Idempotency-Key` | `HttpValidationProblemDetails` with `errors` |
| `400` unreadable request | Malformed JSON, missing body | `BadHttpRequestException`, mapped by `ApiExceptionHandler` (Development) or status-code pages |
| `404` | `ApiProblems.NotFound(detail)`, or no route matched | `ProblemHttpResult` / status-code pages |
| `409` | `ApiProblems.Conflict(detail)`, for invalid state transitions; idempotent request still running | `ProblemHttpResult` |
| `412` | `If-Match` names a version that is no longer current; `ApiProblems.PreconditionFailed(detail)` (section 9) | `ProblemHttpResult` |
| `422` | `Idempotency-Key` reused with a different request; `ApiProblems.UnprocessableContent(detail)` | `ProblemHttpResult` |
| `428` | `If-Match` missing on an endpoint with `RequireIfMatch()`; `ApiProblems.PreconditionRequired(detail)` (section 9) | `ProblemHttpResult` |
| `500` | Any unhandled exception | `ApiExceptionHandler` (`IExceptionHandler`) |

Every problem carries:

- `traceId`: the 32-hex-digit W3C trace id from `Activity.Current` (the id the Aspire dashboard and Azure Monitor
  search by), falling back to `HttpContext.TraceIdentifier`. A caller that sends `traceparent` gets its own trace id back.
- `instance`: the request path (`PathBase` + `Path`). The query string is left out because it can carry PII.

Outside Development a `500` has the title "An unexpected error occurred." and no `detail`, exception type or stack
trace. In Development it adds `detail` (the exception message) and an `exception` member with the type and stack
trace. A client that only accepts `text/html` still gets `application/problem+json`.

### The FHIR facade: OperationOutcome instead

A FHIR endpoint answers errors in FHIR's format, not RFC 9457
([ADR-022](../decisions/022-fhir-r4-facade-with-the-firely-sdk.md)). A context that serves FHIR (care-management,
coordination, monitoring) maps its FHIR R4 facade at `/fhir/r4` with `app.MapCareBridgeFhir()`, outside the
`/api/v{n}` groups, and `services.AddCareBridgeFhir()` registers `FhirProblemDetailsWriter` ahead of ASP.NET Core's
ProblemDetails writer: every problem of a request under `/fhir/r4`, from the table above or from the facade, is written
as an `OperationOutcome` in `application/fhir+json`, with the status's FHIR issue type (`400` invalid, `401` login,
`403` forbidden, `404` not-found, `409` conflict, `413` too-costly, `415` not-supported, `422` processing, `500`
exception), validation errors as one issue each, and the trace id in the extension
`https://carebridge.example/fhir/StructureDefinition/trace-id`. The facade's own refusals add the FHIRPath of the
element at fault in `expression`. Requests outside `/fhir/r4` are unaffected. The FHIR endpoints use
`WithIdempotency()` and `RequirePermission(...)` like any other endpoint, and are excluded from the OpenAPI document
(`ExcludeFromDescription()`): a FHIR client reads `GET /fhir/r4/metadata`, the CapabilityStatement. See the
[care-management README](../../src/Contexts/CareManagement/README.md#fhir-r4-facade). The plumbing is the building
block [`CareBridge.BuildingBlocks.Fhir`](../../src/BuildingBlocks/CareBridge.BuildingBlocks.Fhir/README.md).

**The read-only export (#115)** follows the REST API's rules in FHIR's terms. `fhir.MapFhirExport<TSource>()` maps
`GET /fhir/r4/{Type}/{id}` and `GET /fhir/r4/{Type}`, each with the one permission of the type's REST read, over an
`IFhirExportSource` that maps the REST read's own response. The search's only criterion is the patient of a case,
`patient:identifier=https://carebridge.example/fhir/sid/case|{caseId}`; paging is the REST API's cursor pagination
(section 7) in FHIR's parameters, `_count` for the page size and the opaque `cursor` in the `searchset` Bundle's `next`
link (which is fetched as is). Every other parameter is a `400` `OperationOutcome`, never ignored, so a client is never
handed more than it asked for. An id that is not a GUID, or names nothing, is a `404`.

## 6. OpenAPI and Scalar

- **Version:** OpenAPI **3.1** (the .NET 11 default is 3.2). Scalar, Kiota, Spectral and most CI diff tools read 3.1.
  The runtime option and the build-time option are pinned to the same version.
- **Content:** title = `CareBridgeApiOptions.ServiceName` (default: the application name), version = the document
  name (`v1`), one tag per endpoint group, typed responses, the default `500` problem, the `Idempotency-Key`
  header on endpoints that use `WithIdempotency()`, the required `If-Match` header and the `412` and `428` problems
  on endpoints that use `RequireIfMatch()`, and the `ETag` response header on endpoints that use `WithEntityTag()`.
- **Development only:** the JSON document at `/openapi/{documentName}.json` and the Scalar UI at `/scalar`. Neither is
  mapped in other environments; the published document is the build-time file.

### Build-time generation

Each context's `.Api` project references `Microsoft.Extensions.ApiDescription.Server`, which runs the app's entry
point with a mock server after every build and writes the documents:

```xml
<PropertyGroup>
  <OpenApiDocumentsDirectory>$([MSBuild]::NormalizeDirectory('$(MSBuildThisFileDirectory)', '..', '..', '..', '..', 'artifacts', 'openapi'))</OpenApiDocumentsDirectory>
  <OpenApiGenerateDocumentsOptions>--file-name <Context> --openapi-version OpenApi3_1</OpenApiGenerateDocumentsOptions>
</PropertyGroup>
```

| Document | File |
|---|---|
| `v1` | `artifacts/openapi/<Context>.json` |
| `v2` and later | `artifacts/openapi/<Context>_v2.json` |

```bash
dotnet build CareBridge.slnx                       # writes artifacts/openapi/*.json for every context
dotnet build src/Contexts/<Context>/<Context>.Api --tl:off   # one context, with the generator's log lines visible
```

CI publishes `artifacts/openapi/*.json` as a build artifact (#44). `artifacts/` is gitignored. The file name may
only contain letters, digits, `_`, `-` and spaces, which is why it is the context name rather than the project name.

Because the generator runs `Program.cs`, startup code must not need a database or secrets just to build the host.
If it ever does, guard it with `Assembly.GetEntryAssembly()?.GetName().Name != "GetDocument.Insider"`.

Messaging does: `AddCareBridgeMessaging` needs both connection strings, and Wolverine checks its message store and
starts its transports when the host starts. The template's `InfrastructureHostingExtensions.AddInfrastructure`
therefore checks for `GetDocument.Insider`. When the generator is running, it supplies placeholder connection
strings that are never opened, and it calls `DisableAllWolverineMessagePersistence()` and
`DisableAllExternalWolverineTransports()`. A normal start is unchanged.

### OpenAPI snapshots for the SPA

The SPA generates its typed API client, and the MSW handlers of its tests, from each context's OpenAPI document
([#53](https://github.com/artemsemdev/CareBridge/issues/53), `src/Frontend/src/shared/api/README.md`). It needs
the document in the repository, because `artifacts/` is not committed and the frontend CI job does not build .NET:

| What | Where |
|---|---|
| The canonical snapshot of a context's `v1` document | `contracts/openapi/<context>.v1.json`, committed (`<context>` in kebab-case, the BFF route segment: `care-management`) |
| Later versions | `contracts/openapi/<context>.v2.json`, and so on |
| Where it comes from | The build-time document above (`artifacts/openapi/<Context>.json`), copied unchanged |
| Who reads it | `src/Frontend/openapi.config.ts` (one line per context), then `pnpm api:generate` in `src/Frontend` |

Next to the event schemas in `contracts/events`, the folder holds every contract a context publishes. A change to a
context's API is therefore one pull request: the endpoint, the new snapshot, the regenerated client
(`src/Frontend/src/shared/api/generated`) and whatever the type check then asks the SPA to change. `pnpm api:check`
fails the `web` job when the generated client does not match the snapshots.

The context's API tests keep the snapshot honest, as the contract tests do for the event schemas
(`CAREBRIDGE_EXPORT_EVENT_SCHEMAS`): `OpenApiSnapshotTests` in `tests/<Context>.Api.Tests` fails when the committed
snapshot differs from the build-time document (a final newline aside), and checks that the build-time document equals
the one the running API serves. To refresh it after an intended change, locally:

```bash
CAREBRIDGE_EXPORT_OPENAPI=true dotnet test tests/<Context>.Api.Tests --filter "FullyQualifiedName~OpenApiSnapshotTests"
```

On a build server (`CI=true`) the switch is ignored and `ExportMode_IsNotUsedOnBuildServers` fails, so CI only ever
compares. The copy is a test step rather than a build step so that a build never rewrites a tracked file, and CI
compares what the developer committed. CareManagement (#63) is the first context with a snapshot,
`contracts/openapi/care-management.v1.json`; the SPA adds it to `openapi.config.ts` when it first calls the context
(#66). Until then the SPA proves the pipeline on the template's own document:
`src/Frontend/src/shared/api/__fixtures__/sample-context.v1.json`, which `scripts/ci/verify-context-template.sh`
compares with the document of the context it generates.

A context may add `example` values to its operations with `AddOpenApiOperationTransformer` (CareManagement's
`Features/Shared/CaseApiExamples.cs`): synthetic, and valid instances of their schemas, because the generated MSW
handlers answer with them. Where an operation has none, the handlers derive deterministic values from the schemas.

## 7. Cursor pagination

```csharp
private static Ok<PagedResponse<CaseSummary>> Handle(string? cursor, int? pageSize, CursorPaginator paginator, CaseDb db)
{
    var page = paginator.ParseRequest<Guid>(cursor, pageSize, scope: "cases");
    var rows = db.Cases
        .Where(c => !page.HasCursor || c.Id > page.After)
        .OrderBy(c => c.Id)
        .Take(page.FetchSize)                    // pageSize + 1
        .Select(...).ToList();
    return TypedResults.Ok(paginator.ToPage(rows, page, c => c.Id));
}
```

- **Response:** `PagedResponse<T>` with `items`, `nextCursor` (null on the last page) and `hasMore`. The extra item
  fetched by `FetchSize` tells whether another page exists without a count query.
- **Query parameters:** `cursor` and `pageSize` (default 25, maximum 100; configurable).
- **Cursor format:** `base64url(protect(scope, 0x01 || json(lastKey)))`. The key can be any JSON-serializable type,
  for example a record of a sort column and an id.
- **Tamper safety:** a cursor that is modified, truncated, signed with another key, issued for another listing
  (`scope`) or not a cursor at all is rejected with a `400` validation problem on `cursor`. Property-based tests
  (CsCheck) check this for every byte position.

### Sorting

A listing that offers more than one order takes a `sort` query parameter
([#207](https://github.com/artemsemdev/CareBridge/issues/207); CareManagement's `GET /api/v1/cases` is the first):

- **Values:** one field name in camelCase, as the response spells it, for ascending (`dischargeDate`), or with a
  leading `-` for descending (`-dischargeDate`). One key per request, no comma lists, no `+`. The match is exact.
  This is the JSON:API spelling: one short token that needs no escaping in a URL and reads well in the SPA's address
  bar. It replaces the `?sort=field:asc|desc` form of the v0.6 conventions
  ([API and event contracts](../archive/v0.6/architecture/api-and-event-contracts.md)), as `pageSize` replaced `limit`.
- **A fixed set.** The listing accepts only the orders it documents and has an index for. The OpenAPI parameter lists
  them as a string `enum` with the `default`, so the generated SPA client types `sort` as a union. Anything else is a
  `400` validation problem on `sort` that lists the accepted values.
- **Default:** the order without `sort`, documented as the `default`. Clients leave it out rather than send it.
- **Total order:** the id breaks ties, in the same direction as the sort key, so keyset pagination never repeats or
  skips an item across pages (the key alone is rarely unique: many cases share a discharge date).
- **Cursors are per sort.** The cursor's key records the sort and the last item's sort value and id
  (`{ "sort": "status", "statusRank": 1, "id": "..." }` inside the protected payload). A cursor used with another
  `sort` is a `400` validation problem on `cursor`, never a silently wrong page; the client starts again from the
  first page. Filters are not part of the cursor: changing them also means starting again.
- **Domain orders, not alphabetical ones.** When a field's natural order is not its spelling (a status), the listing
  documents the order it uses and sorts by a rank, not by the stored text. CareManagement keeps the rank in a stored
  generated column (`cases.status_rank`) so the order is a plain indexed column.
- **Indexes:** one B-tree index on `(sort column, id)` per sort key. PostgreSQL scans it in either direction, so one
  index serves the ascending and the descending sort.

**Keys, never in source code:**

| `CareBridge:Api:Pagination:CursorSigningKey` | Protector | Notes |
|---|---|---|
| Not set (default) | `DataProtectionCursorProtector`: ASP.NET Core Data Protection, authenticated encryption, one purpose per scope | Keys live in the Data Protection key ring. Replicas must share a persisted key ring. |
| Base64, at least 32 bytes | `HmacCursorProtector`: payload + HMAC-SHA256 tag over scope and payload | Every replica needs the same key. Supply it through user secrets, the `CareBridge__Api__Pagination__CursorSigningKey` environment variable or a secret store. Generate one with `openssl rand -base64 32`. |

## 8. `Idempotency-Key`

`WithIdempotency(required: false)` on a `POST` endpoint applies the IETF `Idempotency-Key` header draft:

| Request | Response |
|---|---|
| First request with a key | Runs normally; status, `Content-Type`, `Location`, `ETag` and body are stored for 24 hours |
| Same key, same request | The stored response, with `Idempotent-Replayed: true`. Binding, validation and the handler do not run again. |
| Same key, different request | `422` problem |
| Same key while the first request is still running | `409` problem |
| First request ends in `5xx` or throws | The key is released, so the client can retry |
| No key, `required: false` | Runs without idempotency |
| No key, `required: true`; or a malformed key | `400` validation problem on `Idempotency-Key` |

- **Fingerprint:** SHA-256 over the method, path, query string and raw body.
- **Scope:** the store key combines the caller (`sub` or name-identifier claim once authentication exists), the HTTP
  method, the route pattern and the client's key. Two users, or two endpoints, can use the same key independently.
- **Why middleware:** ASP.NET Core always runs the built-in validation filter before any endpoint filter, so a filter
  would let validation run again on a retry. A retry must replay the stored response even when validation would now
  fail, for example an async uniqueness rule that the first request itself made false. `UseCareBridgeIdempotency()`
  therefore runs as endpoint-aware middleware (after routing, before binding). `WithIdempotency()` adds the endpoint
  metadata, the OpenAPI header and responses, and a guard filter that fails with a `500` if the middleware is missing.
- **Store seam:** `IIdempotencyStore`. The default `InMemoryIdempotencyStore` is atomic within one process only.
  A context that runs several replicas registers a shared store after `AddCareBridgeApi()`, for example a PostgreSQL
  table from the data building block (#38) whose `TryReserveAsync` is an `INSERT ... ON CONFLICT DO NOTHING`.
  The store is resolved per request, so a scoped, `DbContext`-based store works.

## 9. Entity tags and `If-Match`

Optimistic concurrency for endpoints that change a resource, with the helpers in `Concurrency/`:

```csharp
group.MapGet("/{id:guid}", Get).WithEntityTag();            // documents the ETag response header
group.MapPost("/{id:guid}:transition", Change).RequireIfMatch();   // If-Match required: 428 without it

// In the handler: the version of the row (for example PostgreSQL's xmin, the data building block's concurrency token).
var etag = EntityTags.FromVersion(version);                  // "4711", a strong entity tag
if (httpContext.Request.CheckIfMatch(etag) is IfMatchResult.Failed)
{
    httpContext.Response.SetEntityTag(etag);                 // the current version, so the client can read it again
    return ApiProblems.PreconditionFailed("The resource changed since it was read.");   // 412
}

httpContext.Response.SetEntityTag(EntityTags.FromVersion(newVersion));
```

| Request | Response |
|---|---|
| No `If-Match` on a `RequireIfMatch()` endpoint | `428` problem, before binding the body or running the handler |
| `If-Match` with the current entity tag, a list that contains it, or `*` | The change is made; the response carries the new `ETag` |
| `If-Match` with another tag, a weak tag (`W/"..."`) or an unparseable value | `412` problem with the current `ETag` |

- **Strong comparison** (RFC 9110, section 13.1.1): a weak tag never matches `If-Match`.
- **Check twice:** the handler compares `If-Match` with the version it loaded, and the save is conditional on the
  same version (EF Core's concurrency token), so a writer that slips in between is also a `412`, not a lost update.
- **Idempotency:** a replayed response (section 8) carries the `ETag` of the first response.
- **Why in the building block:** every context with a mutable resource needs the same header parsing, problems and
  OpenAPI description; the version itself stays the context's choice.

## 10. Configuration reference

```json
{
  "CareBridge": {
    "Api": {
      "ServiceName": "CareManagement",
      "Pagination": { "DefaultPageSize": 25, "MaxPageSize": 100 },
      "Idempotency": { "Retention": "1.00:00:00", "InFlightTimeout": "00:01:00", "MaxKeyLength": 255 }
    }
  }
}
```

`CursorSigningKey` is deliberately absent from the example: it is a secret (section 7). Invalid values fail at
startup (`ValidateOnStart`).

## 11. Tests

`tests/BuildingBlocks.Api.Tests` runs against `tests/BuildingBlocks.Api.SampleApi`, a small host with widgets
endpoints in `v1` and `v2`:

| Suite | Covers |
|---|---|
| Component (`WebApplicationFactory`) | Validation (sync, async, route values, malformed JSON) as ProblemDetails; `404`, `409` and `500` shapes with `traceId` and `instance`; no exception details outside Development; versioned routes; idempotency replay, mismatch, missing and malformed keys, scoping; entity tags, `428` and `412` (missing, stale, weak, unparseable `If-Match`, `*`) and the replayed `ETag`; pagination walks, default page size, tampered, foreign and wrongly signed cursors, page size limits |
| Property-based (CsCheck) | Cursor round-trip for `long`, `Guid`, string and composite keys with both protectors; any modified byte, truncation, other scope, other key and arbitrary text are rejected |
| Contract (Verify) | Snapshots of the build-time OpenAPI documents (`OpenApi/Snapshots/*.verified.json`); the build-time document equals the runtime document |
| Unit | `InMemoryIdempotencyStore` (exclusive reservation under contention, expiry, release) and error-key naming |

When an API change is intended, run the tests, review the `.received.json` diff and rename it to `.verified.json`.
`Verify.XunitV3` is pinned to 32.0.1, the last MIT-licensed release: from 33.0 the core `Verify` package ships under
the "Open Source Maintenance Fee" EULA and a build-time sponsorship check. Moving past 32.x is a licensing decision
for the repository owner.
