# CareBridge.BuildingBlocks.Fhir

The FHIR R4 plumbing the contexts share ([ADR-022](../../../docs/decisions/022-fhir-r4-facade-with-the-firely-sdk.md),
[#114](https://github.com/artemsemdev/CareBridge/issues/114), [#115](https://github.com/artemsemdev/CareBridge/issues/115)).
It wraps the Firely SDK (`Hl7.Fhir.R4`) and references `CareBridge.BuildingBlocks.Api` and
`CareBridge.BuildingBlocks.Security`; it references no context, and a context's `*.Domain` may not use it
(`tests/Architecture.Tests`).

| Type | What |
|---|---|
| `FhirHostingExtensions` | `services.AddCareBridgeFhir()` registers `FhirProblemDetailsWriter` ahead of ASP.NET Core's writer, so every problem under `/fhir/r4` is an `OperationOutcome`; `app.MapCareBridgeFhir()` returns the `/fhir/r4` group, excluded from the OpenAPI document. |
| `FhirConventions` | The base path, media type, body limit, the canonical base `https://carebridge.example/fhir` and its identifier and code systems (`sid/case`, `sid/patient-ref`, `sid/user`, `CodeSystem/{name}`), LOINC, UCUM, ICD-10-CM, the trace-id extension. |
| `FhirJson`, `FhirResults`, `OperationOutcomes` | Parsing and writing FHIR JSON with the SDK, results for resources and outcomes, outcomes that never repeat a submitted value. |
| `FhirExports`, `FhirExportResource` | The table of exported types: `CarePlan` (care-management, `careplans.read`), `Task` (coordination, `coordination.read`), `Observation` (monitoring, `observations.read`), each with its patient search parameter. |
| `IFhirExportSource`, `FhirExportEndpoints.MapFhirExport<TSource>()` | What a context implements to export a type (read by id, one page of a case's resources), and the two endpoints over it: `GET /fhir/r4/{Type}/{id}` and `GET /fhir/r4/{Type}`, each with the type's permission. |
| `FhirSearch` | The search: `patient:identifier`, the case system and a case id, exactly once, `_count`, `cursor`, `_format`; any other parameter is a `400` issue. The `searchset` Bundle with its `self` and `next` links. |
| `FhirReferences`, `FhirIds`, `FhirCodes` | The patient of a case (a logical reference by the case identifier), a user, a literal reference; ids as GUIDs; a `CodeableConcept` with a display. |
| `FhirExportCapabilities` | The CapabilityStatement entry of an exported type, which care-management's statement lists for the whole base. |

A context exports a type in three steps: an `IFhirExportSource` that maps the REST read's own response, a row in
`FhirExports`, and `app.MapCareBridgeFhir().MapFhirExport<TSource>()` with the source registered as scoped. The BFF
needs a row in `Proxy/FhirRoutes.cs` and one in `AccessAudit/AuditedReads.cs`. Tests pin the three tables to the same
types (`FhirExportsTests`, and in `tests/Bff.Tests` `FhirRouteTests` and `AuditedReadsTests`), so they change together.

Tests: `tests/BuildingBlocks.Fhir.Tests` (outcomes, the search, the export table and its CapabilityStatement entries).
Its `Validation/R4Validator.cs` validates FHIR JSON against the R4 core StructureDefinitions with the Firely validator
(`Firely.Fhir.Validation.R4`) and the R4 specification package (`Hl7.Fhir.Specification.Data.R4`), offline; the API
tests of the three exporting contexts link it (with `Validation/FhirHttp.cs`) to validate every resource they serve.
