# Demo data

**Document type:** Reference
**Last updated:** 2026-12-03

The local demo runs on one synthetic caseload (ADR-010: synthetic data only). Three places create data for it, and none
of them references another's projects: care management's migrator seeds the cases, monitoring's migrator seeds a week of
home readings, and the device simulator (`tools/DeviceSimulator`, #73) sends live readings. They line up because they
use the same fixed case ids, written as literals in each place. This page is the one list of those ids. Change it
first, then every copy below, in the same pull request.

## The caseload

The case id is `0190d000-0000-7000-8000-` followed by the patient reference's six digits, padded to twelve. A version 7
UUID layout, chosen so the ids look like the ones intake generates, and recognizable at a glance.

| Patient | Case id | Diagnosis (ICD-10-CM) | Case status (seed) | Seeded readings | Device simulator scenario |
|---|---|---|---|---|---|
| `PT-900001` | `0190d000-0000-7000-8000-000000900001` | Heart failure, `I50.9` | Active | A week: weight, blood pressure, heart rate | `deteriorating-heart-failure` |
| `PT-900002` | `0190d000-0000-7000-8000-000000900002` | COPD, `J44.1` | Active | A week: SpO2, heart rate | `stable` |
| `PT-900003` | `0190d000-0000-7000-8000-000000900003` | Aftercare following surgery, `Z48.812` | Active | None | `stable` |
| `PT-900004` | `0190d000-0000-7000-8000-000000900004` | Type 2 diabetes, `E11.65` | Active | A week: glucose | `missed-readings` |
| `PT-900005` | `0190d000-0000-7000-8000-000000900005` | Myocardial infarction, `I21.4` | On hold | None | None |
| `PT-900006` | `0190d000-0000-7000-8000-000000900006` | Pneumonia, `J18.9` | Readmitted | None | None |
| `PT-900007` | `0190d000-0000-7000-8000-000000900007` | Urinary tract infection, `N39.0` | Closed, goals met | None | None |
| `PT-900008` | `0190d000-0000-7000-8000-000000900008` | Cerebral infarction, `I63.9` | Closed, patient declined | None | None |

Every name, reference, diagnosis and value is synthetic. Nothing refers to a real person.

## Where the ids live

| Context or tool | File | What it does with them |
|---|---|---|
| Care management | `src/Contexts/CareManagement/CareManagement.Migrator/DemoCaseSeeder.cs` (`CaseIdOf`) | Opens the eight cases with these ids, through the same intake steps as the API (`CaseIntake.Open` with a fixed id, `Case.Open(Guid id, ...)`) |
| Monitoring | `src/Contexts/Monitoring/Monitoring.Migrator/DemoObservationSeeder.cs` (`CaseIdOf`) | Records a week of readings for `PT-900001`, `PT-900002` and `PT-900004` |
| Device simulator | `tools/DeviceSimulator/Scenarios/DemoPatients.cs` (`CaseIdOf`) | Sends live readings for `PT-900001` to `PT-900004` ([its README](../../tools/DeviceSimulator/README.md)) |

The tests pin them: `tests/CareManagement.Integration.Tests/Persistence/MigratorTests.cs`,
`tests/Monitoring.Integration.Tests/Persistence/MigratorTests.cs` and
`tests/DeviceSimulator.Tests/Scenarios/ScenarioGeneratorTests.cs`.

## Seeding and existing data

Both seeders are idempotent: they do nothing when their table already has a row, because the migrators run on every
start. A care-management database seeded before the ids were fixed (before #73) keeps its generated ids, so monitoring's
readings and the simulator's do not match its cases. Start from empty databases once:

```bash
aspire run -- --AppHost:PersistData=false   # throwaway volumes for this run
# or delete the PostgreSQL data volume (docker volume ls | grep postgres) and run again
```

The ids link the contexts only by value. Monitoring keeps no copy of the caseload (#71 decided against a projection of
active cases), so it accepts a reading for any case id. The demo's on-hold case has milestones past their grace period:
care-management's scheduler marks them missed on its first run, and monitoring raises their missed-milestone alerts
from `milestone-missed` (#71).
