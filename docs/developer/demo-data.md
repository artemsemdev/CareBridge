# Demo data

**Document type:** Reference
**Last updated:** 2026-12-06

The demo runs on one synthetic caseload (ADR-010: synthetic data only). Four places create data for it, and none of them
references another's projects:

- care management's migrator seeds the eight fixed cases;
- monitoring's migrator seeds a week of home readings;
- the device simulator (`tools/DeviceSimulator`, #73) sends live readings;
- the synthetic data generator (`tools/SyntheticData`, #99) resets the demo and populates the full dataset through the
  APIs: the eight fixed cases, 52 generated ones and 30 days of history.

They line up because they use the same fixed case ids, written as literals in each place. This page is the one list of
those ids and of the story scenarios. Change it first, then every copy below, in the same pull request.

## The caseload

The case id is `0190d000-0000-7000-8000-` followed by the patient reference's six digits, padded to twelve. A version 7
UUID layout, chosen so the ids look like the ones intake generates, and recognizable at a glance. The generated patients
follow the same rule, so every case of the dataset has a fixed id.

| Patient | Case id | Diagnosis (ICD-10-CM) | Discharged | Case status | Seeded readings | Story scenario (generator) | Device simulator scenario |
|---|---|---|---|---|---|---|---|
| `PT-900001` | `0190d000-0000-7000-8000-000000900001` | Heart failure, `I50.9` | 2 days ago | Active | A week: weight, blood pressure, heart rate | `deteriorating-heart-failure` | `deteriorating-heart-failure` |
| `PT-900002` | `0190d000-0000-7000-8000-000000900002` | COPD, `J44.1` | 5 days ago | Active | A week: SpO2, heart rate | `copd-recovery` | `stable` |
| `PT-900003` | `0190d000-0000-7000-8000-000000900003` | Aftercare following surgery, `Z48.812` | 3 days ago | Active | None | None | `stable` |
| `PT-900004` | `0190d000-0000-7000-8000-000000900004` | Type 2 diabetes, `E11.65` | 14 days ago | Active | A week: glucose | `missed-readings` | `missed-readings` |
| `PT-900005` | `0190d000-0000-7000-8000-000000900005` | Myocardial infarction, `I21.4` | 9 days ago | On hold | None | None | None |
| `PT-900006` | `0190d000-0000-7000-8000-000000900006` | Pneumonia, `J18.9` | 21 days ago | Readmitted | None | None | None |
| `PT-900007` | `0190d000-0000-7000-8000-000000900007` | Urinary tract infection, `N39.0` | 40 days ago | Closed, goals met | None | None | None |
| `PT-900008` | `0190d000-0000-7000-8000-000000900008` | Cerebral infarction, `I63.9` | 30 days ago | Closed, patient declined | None | None | None |
| `PT-900101` to `PT-900152` | `0190d000-0000-7000-8000-000000900101` to `...900152` | Generated (below) | 1 to 30 days ago | Mostly active | None | None | None |

Every reference, diagnosis, value and free text is synthetic. There are no names: patients are `PT-` references only.
Free text says "Synthetic demo", and clinics are called "Synthetic Demo Clinic". Nothing refers to a real person.

## Story scenarios

The generator gives three of the fixed patients a written-out history: no random values. The walkthrough and the demo
video follow them. Each history ends where the device simulator's scenario for the same patient picks up.

| Scenario | Patient | History | Where it leaves the demo |
|---|---|---|---|
| `deteriorating-heart-failure` | `PT-900001` | Readings from the evening of discharge: the weight climbs 2.9 kg within a day (84.6 to 87.5 kg) and the systolic pressure reaches 146 mm[Hg]. | Two open alerts, `trend.weight-gain` and `threshold.systolic-blood-pressure`, with their follow-up tasks unassigned in the work queue. The simulator's `deteriorating-heart-failure` keeps the weight climbing. |
| `copd-recovery` | `PT-900002` | SpO2 dips to 92 % and 91 % on the first evening and the next morning, then recovers to 95 to 96 %. | The alert is resolved with a note and its task completed. Two milestones are done, and the pulmonology visit is booked for the plan's milestone. The simulator's `stable` continues it. |
| `missed-readings` | `PT-900004` | Glucose three times a day and a morning weight; one low glucose (64 mg/dL) on day five; then nothing for the last four days. | The low-glucose alert is resolved. A coordinator's task to call the patient about the missing readings is assigned, and a lab draw is booked. The simulator's `missed-readings` continues the gaps. |

## The generated caseload

`DemoDatasetGenerator` builds the rest with Bogus from a fixed seed: 52 patients, `PT-900101` onward, discharged over the
last 30 days. Their diagnoses select every care-plan template (heart failure, COPD, post-surgical and general for
diabetes, cardiac and infection diagnoses). For each patient it plans:

- **Readings.** The home readings of the patient's profile, once to three times a day, from the day after discharge to
  yesterday. About one in twelve is missed. Baselines stay inside every monitoring rule's limits with a margin.
- **Episodes.** About three in ten monitored patients have one episode: one or two days of readings across a rule (weight
  gain, high systolic pressure, low SpO2, fever, high or low glucose). The care team's handling follows the episode's
  age: resolved with a note when it ended four or more days ago, acknowledged with the task assigned when it ended two or
  three days ago, and left open when it was yesterday.
- **Milestones.** Milestones due before today are mostly completed, and a few are skipped with a reason. The rest are left
  for the scheduler to mark missed.
- **Coordination work.** Some active cases get a manual task, open, assigned or completed. The visits for appointment
  milestones in the next three weeks are booked, and now and then a lab draw.
- **Outcome.** A few cases end on hold, readmitted or closed with an outcome.

**Deterministic.** The dataset depends only on the seed and the day. Each patient has its own stream, a SplitMix64 mix of
the seed and the patient's number, so adding patients does not change the first ones. Nothing reads the clock: every
date counts back from the day of the run. `--plan` prints the dataset without connecting to anything:

```bash
dotnet run --project tools/SyntheticData -- --plan
# Seed 99, 2026-12-05: 60 cases, 4604 readings, 18 alert episodes, 9 manual tasks, 23 appointments.
```

`tests/SyntheticData.Tests` holds the dataset to the contexts:

- its fixed caseload to `DemoCaseSeeder`, and its story patients to the device simulator;
- its templates to `CarePlanTemplateCatalog`, and its codes and limits to monitoring's observation types and rule catalog;
- its readings to monitoring's rules: run through `RuleCatalog.Evaluate`, they raise exactly the planned episodes, no
  more and no fewer.

## Where the ids live

| Context or tool | File | What it does with them |
|---|---|---|
| Care management | `src/Contexts/CareManagement/CareManagement.Migrator/DemoCaseSeeder.cs` (`CaseIdOf`) | Opens the eight cases with these ids, through the same intake steps as the API (`CaseIntake.Open` with a fixed id, `Case.Open(Guid id, ...)`) |
| Monitoring | `src/Contexts/Monitoring/Monitoring.Migrator/DemoObservationSeeder.cs` (`CaseIdOf`) | Records a week of readings for `PT-900001`, `PT-900002` and `PT-900004` |
| Device simulator | `tools/DeviceSimulator/Scenarios/DemoPatients.cs` (`CaseIdOf`) | Sends live readings for `PT-900001` to `PT-900004` ([its README](../../tools/DeviceSimulator/README.md)) |
| Synthetic data generator | `tools/SyntheticData/Dataset/DemoCaseIds.cs` (`CaseIdOf`), `FixedCaseload.cs`, `StoryScenarios.cs` | Opens every case of the dataset with its fixed id through `POST /api/v1/cases` (optional `id`, #99) ([its README](../../tools/SyntheticData/README.md)) |

The tests pin them:

- `tests/CareManagement.Integration.Tests/Persistence/MigratorTests.cs`
- `tests/Monitoring.Integration.Tests/Persistence/MigratorTests.cs`
- `tests/DeviceSimulator.Tests/Scenarios/ScenarioGeneratorTests.cs`
- `tests/SyntheticData.Tests/Dataset/FixedCaseloadTests.cs`

The E2E suite (`tests/e2e`) relies on them too.

## Reset the demo

The reset empties the demo data of every context database and populates the dataset again through the APIs. It is manual
only, never scheduled:

- **Locally:** the dashboard resource `demo-reset` waits as *Not started*. Its **Reset demo data** command, with a
  confirmation, runs it once. So does its **Start** button. `aspire run -- --AppHost:GenerateDemoData=true` runs it as soon
  as the APIs are up.
- **Azure:** the Container Apps job `demo-reset` has a manual trigger only:
  `az containerapp job start --name demo-reset --resource-group <group>` ([Azure](../deployment/azure.md#demo-reset)).

What it empties and keeps:

- **Empties:** every table of the six context databases (cases, plans, readings, alerts, tasks, appointments,
  notifications, audit records, insights projections) and Wolverine's inbox, outbox and dead letters, in one
  `TRUNCATE ... RESTART IDENTITY CASCADE` per database.
- **Keeps:**
  - the schema and `__EFMigrationsHistory`;
  - Wolverine's node tables;
  - insights' `projection_rebuilds` (emptied, it would make the migrator rebuild the projections at its next start);
  - the BFF's sessions and Data Protection keys;
  - the Mailpit inbox.
- **Records:** the run in the BFF database's `demo_runs` table. `GET /bff/demo/status` reads it.

Run it while the demo is idle. Messages in flight on the Service Bus when the tables are emptied, and readings the device
simulator sends during the reset, can land among the new data. Stop the simulator first, and start it again afterwards.

Measured on the local stack (Apple silicon laptop, Docker Desktop, 2026-12-05), from the dashboard command to the
job's exit, with the default dataset:

| Run | Times | Generator's own count |
|-----|-------|-----------------------|
| Fresh environment (throwaway volumes, right after the stack turned healthy), 3 runs | 37 s, 53 s, 60 s | 32 s, 51 s, 50 s |
| Reset of a populated environment, 4 runs | 10 s, 14 s, 53 s, 126 s | 4 s, 3 s, 47 s, 124 s |

The API calls take about 3 seconds. The rest is the alerts step waiting for coordination's follow-up tasks, which travel
over the Service Bus after the run's 4,604 `observation-recorded` events. The local emulator throttles that burst
(`50002 ... is being throttled`, [#287](https://github.com/artemsemdev/CareBridge/issues/287)), so the time varies from
run to run. The 126-second run waited two minutes, the setting at the time, and left 13 alerts or their tasks
untriaged. The wait (`SyntheticData:SettleTimeout`) is now five minutes: a throttled broker makes a run longer, and
leaves work untriaged only if it holds the tasks for more than five minutes.

### `GET /bff/demo/status`

The contract of the demo banner (#100). It needs no session, only the anti-forgery header (`X-CSRF: 1`), and returns no
patient or user data:

```json
{ "lastResetAt": "2026-12-05T09:30:15+00:00", "seed": 99, "synthetic": true }
```

- `lastResetAt` is the end of the last run, or `null` before the first.
- `seed` is that run's seed, or `Bff:Demo:Seed` (99) before the first.
- `synthetic` is always `true`.

The BFF caches the answer for 15 seconds.

## Back-dating

The dataset has 30 days of history, but the generator goes through the real APIs: every integration event, alert, task,
notification, audit record and insights projection is the one production would make. Only two values are back-dated,
because the APIs take them from the caller:

- the **discharge date** of a case, which intake accepts up to 365 days back;
- the **effective time** of a reading, which monitoring accepts up to 365 days back.

Everything else happens at the time of the run. A case is opened, its milestones completed, its alerts raised and
handled, its tasks and appointments created and its status changed within the minute or two the run takes. What that
means for the demo:

- The case list, the plans' due dates, the readings and their charts show the 30 days as intended.
- Alerts are raised when the readings arrive, so an alert about a reading from last week shows today's raised time
  (`raisedAt`): its acknowledgement SLA, escalation and follow-up task count from the run, as they would for a device
  batch that arrived late. Each rule alert also carries the time its reading was taken (`effectiveAt`, in the alert's
  evidence and in `alert-raised`, #306), and insights counts it as raised on that day. Insights' alerts-per-day chart
  therefore shows the raised alerts across the 30 days. The acknowledgements and resolutions the run makes land on the
  day of the reset.
- The audit trail and the case timeline show the whole history at the time of the reset, in the order the generator
  sent it.
- Milestones due before today that the dataset leaves open are marked missed by care management's scheduler at its next
  run. Monitoring then raises their missed-milestone alerts, which coordination turns into tasks.
- Appointments are always in the future: the API books them only ahead of now.

The alternatives were rejected:

- **Writing rows with historical timestamps into each context's database** would bypass the domain, the outbox and so
  the other contexts' projections, audit and insights. It also breaks the rule that each context owns its data
  (ADR-014).
- **An API or header that lets a caller set the time** would add attack surface to production endpoints for a demo
  feature.

## Seeding and existing data

Both seeders are idempotent: they do nothing when their table already has a row, because the migrators run on every
start. After a reset the tables are empty but the migrators do not run again, so the generator's data is the only data.
A care-management database seeded before the ids were fixed (before #73) keeps its generated ids, so monitoring's
readings and the simulator's do not match its cases. Start from empty databases once, or run the reset:

```bash
aspire run -- --AppHost:PersistData=false   # throwaway volumes for this run
# or delete the PostgreSQL data volume (docker volume ls | grep postgres) and run again
```

The ids link the contexts only by value. Monitoring keeps no copy of the caseload (#71 decided against a projection of
active cases), so it accepts a reading for any case id. The demo's on-hold case has milestones past their grace period:
care-management's scheduler marks them missed on its first run, and monitoring raises their missed-milestone alerts
from `milestone-missed` (#71).
