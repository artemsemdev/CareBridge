# FHIR R4 discharge Bundles

Synthetic discharge Bundles for the FHIR R4 facade of care-management
([ADR-022](../../docs/decisions/022-fhir-r4-facade-with-the-firely-sdk.md), #114). Every patient, reference, date and
id in them is made up ([ADR-010](../../docs/decisions/010-synthetic-data-only.md)); the identifiers use the reserved
domain `carebridge.example`.

Each file is a `transaction` Bundle for `POST /fhir/r4/Bundle` (or `POST /fhir/r4`) with
`Content-Type: application/fhir+json`. Through the BFF it needs a signed-in session with `cases.write` (Cora, the care
coordinator) and the `X-CSRF: 1` header, like every API call. The rules a Bundle must follow are in the
[care-management README](../../src/Contexts/CareManagement/README.md#fhir-r4-facade).

## Accepted

| File | Patient reference | Primary diagnosis | Discharged | Care plan |
|---|---|---|---|---|
| `heart-failure-discharge.json` | `PT-0091001` | I50.9 Heart failure, unspecified | 2026-11-30 | heart-failure |
| `copd-exacerbation-discharge.json` | `PT-0091002` | J44.1 COPD with (acute) exacerbation, ranked 1; E11.9 as a second Condition | 2026-11-28 | copd |
| `post-surgical-discharge.json` | `PT-0091003` | Z47.1 Aftercare following joint replacement surgery | 2026-12-01 | post-surgical |
| `pneumonia-discharge.json` | `PT-0091004` | J18.9 Pneumonia, unspecified organism | 2026-11-27 | general |

## Refused (`invalid/`)

| File | Status | Why |
|---|---|---|
| `invalid/encounter-without-class.json` | `400` | The Encounter has no `class`, which R4 requires: the parser refuses it. |
| `invalid/batch-bundle.json` | `422` | The Bundle is a `batch`, not a `transaction`. |
| `invalid/diagnosis-outside-value-set.json` | `422` | The Condition's ICD-10-CM code, R69, is not in the discharge-diagnosis value set. |
| `invalid/discharge-in-the-future.json` | `422` | The Encounter ended in 2099. |

## Dates

The discharge dates are fixed, and intake accepts a discharge at most 365 days old, so the accepted files age out
during 2027. The tests do not depend on that: `FhirSampleTests` checks the files as they are with the clock set to
2026-12-06, and `FhirIntakeTests`, which posts them to the running API, moves each Encounter's period forward by the
days since then and gives each Bundle a new patient reference. A file added here needs a row in the tables of
`tests/CareManagement.Api.Tests/Fhir/FhirSampleTests.cs` (and, if accepted, `FhirIntakeTests.cs`); the tests fail
until it has one.
