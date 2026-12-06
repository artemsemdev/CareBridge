# ADR-022: FHIR R4 Facade with the Firely SDK

**Status:** Accepted
**Date:** 2026-12-06
**Deciders:** Solution architect
**Supersedes:** [ADR-003](003-azure-health-data-services-fhir.md)
**Related:** [#114](https://github.com/artemsemdev/CareBridge/issues/114) (intake), [#115](https://github.com/artemsemdev/CareBridge/issues/115) (export), [epic #20](https://github.com/artemsemdev/CareBridge/issues/20), [rewrite plan](../v2/rewrite-plan.md) ("Interop"), [ADR-010](010-synthetic-data-only.md), [ADR-014](014-right-sized-service-decomposition.md), [ADR-015](015-technology-stack-and-version-policy.md), [ADR-018](018-identity-oidc-bff.md)

## Context

A discharge reaches CareBridge at intake: a coordinator opens a case with a patient reference, a primary diagnosis
(ICD-10-CM) and a discharge date, through the SPA and `POST /api/care-management/v1/cases`. A hospital system would send
the same discharge as FHIR R4, the interoperability standard of US healthcare: a Patient, the Encounter that ended, and
its Conditions.

[ADR-003](003-azure-health-data-services-fhir.md) (v0.6) chose Azure Health Data Services as a managed FHIR store, fed
by a FHIR gateway service that projected domain events into FHIR resources. None of it was built. The v2 rewrite plan
replaced it with "a FHIR R4 facade with the Firely SDK" as stretch scope (M9): no paid FHIR service, and Azure is never
deployed. Issue #114 asks for the intake half: accept a discharge Bundle, reuse the case-intake slice with its
validation, outbox events and authorization, answer errors as `OperationOutcome`, and publish a CapabilityStatement.
Issue #115 adds a read-only export of care plans, tasks and observations, which live in three contexts.

What the facade needs:

- parse and serialize FHIR R4 JSON, and reject what is not valid R4 (cardinality, primitive formats, required code
  bindings, unknown elements) with the element at fault;
- check what CareBridge needs of the Bundle (one Patient, one finished Encounter, Conditions with a known ICD-10-CM
  code) and map it onto the domain without a second copy of the intake rules;
- keep the context boundaries of [ADR-014](014-right-sized-service-decomposition.md): each context owns its data and
  serves its own resources;
- keep the identity model of [ADR-018](018-identity-oidc-bff.md): the browser reaches APIs only through the BFF, and
  every endpoint requires exactly one permission;
- stay within [ADR-015](015-technology-stack-and-version-policy.md): no commercially licensed runtime dependency, and
  packages that support the .NET version in use.

## Decision

### A facade in the context, not a FHIR store

Each context that speaks FHIR maps a facade at `/fhir/r4` in its own API, next to `/api/v1`. The facade reads FHIR
resources, validates them and maps them onto the context's use cases, and writes FHIR resources from the context's own
data. **No FHIR resource is stored**: the domain model stays the system of record, so there is nothing to keep
consistent and no second copy of patient data.

Care-management serves the intake (#114):

- `POST /fhir/r4` (the FHIR transaction interaction) and `POST /fhir/r4/Bundle` take a `transaction` Bundle of one
  Patient, one finished Encounter and one or more Conditions. The Patient contributes only its CareBridge patient
  reference (an identifier of the system `https://carebridge.example/fhir/sid/patient-ref`), the Encounter's
  `period.end` the discharge date, and the Condition that `Encounter.diagnosis` ranks 1 (or the only one) the primary
  diagnosis. Each needs `cases.write`, the permission of `POST /api/v1/cases`.
- A Bundle that passes becomes an `OpenCaseRequest` for the REST API's intake handler: the same domain rules,
  template selection, transaction and outbox events (`case-opened`, `case-status-changed`, `care-plan-activated`). The
  integration events do not change. The response is a `transaction-response` Bundle with an informational outcome per
  entry; `Idempotency-Key` works as on the REST API.
- `GET /fhir/r4/metadata` returns the CapabilityStatement (`cases.read`), pinned by a snapshot test.
- The endpoints are excluded from the OpenAPI document: a FHIR client discovers the facade from the
  CapabilityStatement, and the SPA's generated clients do not change.

### The Firely SDK for FHIR R4

`Hl7.Fhir.R4` 6.9.0 (Firely .NET SDK; BSD-3-Clause, as are its dependencies `Hl7.Fhir.Base`,
`Hl7.Fhir.Conformance` and `Fhir.Metrics`; `Newtonsoft.Json`, MIT, comes with `Hl7.Fhir.Base`). It ships `net8.0`,
`net10.0` and `netstandard2.1` assemblies; the `net10.0` one runs on .NET 11, and the build and tests run it there. It
is pure managed code, so the lock files stay the same on every platform. Only `CareManagement.Api` references it.

- **Parsing** uses the SDK's `System.Text.Json` deserializer in strict mode, which reports every structural problem with
  its FHIRPath (`Bundle.entry[1].resource.class`). A body that is not R4 is a `400`.
- **Intake rules** are code (`DischargeBundleReader`): the Bundle's type and entries, references between entries, the
  Encounter's status and period, the Conditions' verification status, and the diagnosis codes. A Bundle that breaks
  one is a `422` with the element at fault.
- **Diagnosis codes** are checked against a curated value set, `https://carebridge.example/fhir/ValueSet/discharge-diagnoses`
  (25 ICD-10-CM codes, a FHIR `ValueSet` embedded in the API): every code a care-plan template selects on, and common
  discharge diagnoses that take the general plan. ICD-10-CM is a public-domain code set of the US National Center for
  Health Statistics; the list is a demo selection, not a clinical value set.
- **Profile validation** against StructureDefinitions and a terminology server is not used: the facade needs the R4
  base rules and its own intake rules, both of which it checks.

### Errors are OperationOutcomes

Every error under `/fhir/r4` is an `OperationOutcome` in `application/fhir+json`, the FHIR issue type following the
status (`400` invalid or structure, `401` login, `403` forbidden, `404` not-found, `409` conflict, `413` too-costly,
`415` not-supported, `422` business-rule, code-invalid or processing). A problem-details writer registered ahead of
ASP.NET Core's turns the problems that the framework and the building blocks produce under `/fhir/r4` (authentication,
authorization, routing, idempotency, unhandled exceptions) into outcomes too, so the REST API keeps RFC 9457 problems and
the facade has one error format. Diagnostics name the element but never repeat the value that was sent, since a FHIR
body may carry patient data; the trace id is an extension.

### One FHIR base through the BFF

The browser reaches the facade at `/fhir/r4` on the BFF, the same path as in the context. `Proxy/FhirRoutes.cs` in the
BFF is a table of (path under `/fhir/r4`, context): today `""`, `metadata` and `Bundle` to care-management. The BFF adds
a YARP route per row whose context is configured, with that context's audience and circuit breaker, and forwards the
path unchanged. `/fhir` is an API path for the BFF: session, `X-CSRF: 1`, `401` instead of a redirect, rate limit,
`no-store`, and a `404` for a path no row claims. The export of #115 adds its rows (for example `CarePlan/{**rest}`)
to the same table, so a FHIR client sees one server while each context serves its own resources. No AppHost change is
needed.

## Consequences

**Positive:**

- A discharge can arrive as FHIR R4 and becomes the same case, plan and events as one entered in the SPA: there is one
  intake use case and one set of domain rules.
- No FHIR store, no new deployable and no paid service: nothing to deploy, secure or keep in sync, and nothing changes
  in the AppHost or the generated Azure templates.
- The SDK does the R4 conformance work (structure, cardinality, primitives, required bindings), so the facade's own
  code is the CareBridge-specific rules.
- Context boundaries hold: care-management parses only the resources it maps, and other contexts will serve theirs
  behind the same base.

**Negative:**

- The facade is not a FHIR server: no search, no read of the submitted resources, no history, no XML, no SMART on FHIR.
  The CapabilityStatement says exactly what is supported.
- Most of what a Bundle carries is read past: only the patient reference, the primary diagnosis and the discharge date
  are kept. Secondary Conditions are validated but not stored, because a case has one primary diagnosis.
- `Newtonsoft.Json` becomes a dependency of the care-management API (Wolverine already brought it in), and the SDK is a
  sizeable package; a major SDK version can change its API and needs a deliberate upgrade.
- The curated value set has to follow the care-plan templates: a test fails if a template's code is unreachable.
- The BFF's own errors on `/fhir` paths (`401` without a session, `404`, `413`, `429`, `502` to `504`) stay
  ProblemDetails, since they occur before a context is reached.

## Alternatives Considered

### Keep ADR-003: Azure Health Data Services as the FHIR store

A managed, fully conformant FHIR server with search and history. Rejected: it is a paid Azure service and the project
is never deployed to Azure, so it could not be run or tested; it duplicates the domain's data in a second store; and the
asynchronous projection of ADR-003 adds a consistency problem the domain does not have.

### Self-host an open-source FHIR server (HAPI FHIR, Microsoft FHIR Server)

Full conformance without a paid service. Rejected for the same duplication of data, plus a large stateful service (and,
for HAPI, a JVM) to run locally and in CI for a feature that maps a handful of resources.

### Hand-written models on System.Text.Json

No dependency. Rejected: it means re-implementing R4's structure rules, primitive formats and bindings, the part where
mistakes are easy and the SDK is maintained against the specification.

### One FHIR context or gateway

A dedicated service that owns `/fhir/r4` and calls the contexts. Rejected: a context may not call another context's API
([ADR-014](014-right-sized-service-decomposition.md)), and a gateway would either duplicate the contexts' data or break
that rule. The BFF's route table gives one FHIR base without a new service.

### Profile validation with the SDK's validator

Validating against StructureDefinitions (US Core, for example) with a terminology source. Not needed for the intake:
the R4 base rules and the facade's own rules cover what CareBridge reads, and a profile and terminology setup would be
larger than the feature. It remains an option if a profile is adopted.
