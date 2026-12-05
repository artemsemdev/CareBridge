# Synthetic data generator and demo reset

A .NET job (#99) that resets the demo. It empties the demo data of every context database and populates a deterministic
synthetic dataset through the context APIs, with its own client credentials identity:

- the eight fixed cases and their three story scenarios;
- 52 generated cases;
- 30 days of history.

It runs once and exits with `0` when the environment is populated, `1` otherwise.

Synthetic data only (ADR-010). The dataset, its fixed ids, the story scenarios and the back-dating trade-offs are on one
page: [Demo data](../../docs/developer/demo-data.md).

## Run it

**Locally.** The AppHost adds it in run mode as the resource `demo-reset`. It is manual only:

- `aspire run` shows it in the dashboard as *Not started*. Its **Reset demo data** command, after a confirmation, runs it
  once. So does its **Start** button. While it runs the command is disabled; when it is done the resource shows
  *Finished* and its log ends with `Populated 60 cases, ... in <elapsed>`.
- `aspire run -- --AppHost:GenerateDemoData=true` (or `AppHost__GenerateDemoData=true`) runs it as soon as the APIs are
  up, for a demo that should start populated.

It starts after `care-management`, `monitoring` and `coordination` are healthy. Stop the device simulator first, and start
it again afterwards (see "Reset the demo" in [Demo data](../../docs/developer/demo-data.md#reset-the-demo)).

**Azure.** The AppHost publishes it as the Container Apps job `demo-reset`, with a manual trigger only: no schedule and no
event. One replica, no retry, 30 minutes at most. See [Azure](../../docs/deployment/azure.md#demo-reset). Its container
image, `carebridge-demo-reset`, is built, scanned and pushed like the others
([Container images](../../docs/deployment/container-images.md)).

**Without the AppHost.** `dotnet run --project tools/SyntheticData -- --plan` prints the day's dataset and connects to
nothing. The image's smoke test runs it the same way.

## What a run does

`Population/DemoPopulator.cs`, in order:

1. **Reset.** `Reset/DemoDatabaseReset.cs`. For each context database it runs one
   `TRUNCATE ... RESTART IDENTITY CASCADE` of every table, with a 10-second lock timeout. It keeps
   `__EFMigrationsHistory`, insights' `projection_rebuilds` and Wolverine's node tables, and empties Wolverine's inbox,
   outbox and dead letters. `SyntheticData:Reset=false` skips this step. Opening a case whose id exists then fails with
   a message that says so.
2. **Cases.** Opens every case with its fixed id and back-dated discharge date: `POST /api/v1/cases` with the optional
   `id` (#99). Intake instantiates the care plan.
3. **Milestones.** Completes and skips the milestones the dataset says, with the plan's `ETag`.
4. **Readings.** Records the readings, back-dated, through `POST /api/v1/observations:batch`, in batches of at most 500.
   Each case's readings stay in one batch, in time order, so the trend rule sees the case's whole history.
5. **Alerts.** Waits for the alerts the episodes raise (every 2 seconds, up to `SettleTimeout`), then resolves them with
   a note or acknowledges them. Waits for the follow-up tasks coordination creates from them, then completes them or
   assigns them to the coordinator.
6. **Tasks and appointments.** Creates the manual tasks, then proposes and books the appointments. An appointment for a
   milestone carries the milestone's id.
7. **Case status.** Puts cases on hold, marks them readmitted or closes them. This comes last, because the last two
   cancel the plan.
8. **Record.** Records the run in the BFF database's `demo_runs`, for `GET /bff/demo/status` and the demo banner (#100).

Every call to the APIs uses a fresh `Idempotency-Key`. Up to `MaxParallelism` calls run at once. The run is not
idempotent as a whole: run it again with the reset, the default.

## Settings

| Setting (`SyntheticData:*`) | Default | Meaning |
|---|---|---|
| `Seed` | `99` | The dataset's seed. The same seed and day always give the same dataset. |
| `GeneratedPatients` | `52` | Patients besides the eight fixed ones, 0 to 899. |
| `Reset` | `true` | Empty the context databases first. |
| `CoordinatorSubject` | none; the AppHost sets `synthetic-persona-cora` locally | Who gets the assigned tasks. Without one they stay unassigned. |
| `CareManagement`, `Monitoring`, `Coordination` | `https+http://<context>`, scope `carebridge-<context>` | Each API's base address (service discovery) and the scope of its tokens. In Azure the AppHost sets `api://{tenant}/carebridge-<context>/.default`. |
| `MaxParallelism` | `8` | Calls at once, 1 to 32. |
| `SettleTimeout` | `00:05:00` | How long to wait for the alerts and their tasks (the tasks come over the Service Bus). |

The settings are checked at start-up; an invalid one stops the job with a message that names it.

## Identity

The generator signs in as itself, never as a persona and never through the BFF (ADR-018 §3):

- Keycloak client `carebridge-synthetic-data`. It is confidential, has the client credentials grant only and a service
  account (`sub` `synthetic-data-generator`), and `fullScopeAllowed` is off.
- Its service account holds the client role `SyntheticData.Generate` of `carebridge-care-management`,
  `carebridge-monitoring` and `carebridge-coordination`. It asks for one token per API: the audience's client scope is
  optional, so each token carries one audience.
- In code the role grants what a coordinator and a clinician do to populate a case, and nothing else:
  - `cases.read` and `cases.write`;
  - `careplans.read` and `careplans.write`;
  - `observations.record`;
  - `alerts.read` and `alerts.triage`;
  - `coordination.read`, `coordination.write` and `coordination.assign`.

  It has no audit, insights or notification permission (`ApplicationRolePermissions`).
- The three APIs trust the client besides the BFF: the AppHost sets `CareBridge:Security:MachineClients`
  (`TrustMachineClient`).
- The client secret is a generated secret parameter, `keycloak-synthetic-data-secret`. It is passed to Keycloak (the
  realm file reads `${CAREBRIDGE_SYNTHETIC_DATA_CLIENT_SECRET}`) and to the generator
  (`CareBridge__ClientCredentials__ClientSecret`). It is never in a tracked file.
- In Azure it is an app registration in the external tenant, created by hand
  ([infra/entra/README.md](../../infra/entra/README.md#synthetic-data-generator)). Its client ID is the deployment
  parameter `synthetic-data-client-id`, and its secret is the Key Vault secret `synthetic-data-client-secret`.

The reset itself does not go through the APIs: it connects to the databases with the AppHost's connection strings.
Locally that is the PostgreSQL owner. In Azure it is the job's managed identity, which the AppHost makes a PostgreSQL
administrator, like the migrators.

## Tests

```bash
dotnet test tests/SyntheticData.Tests     # no Docker
```

- Determinism: the same seed and day give the same dataset; another seed gives other generated patients and the same
  fixed ones; more patients leave the first ones as they were.
- The fixed caseload against `DemoCaseSeeder`, and the story patients against the device simulator's scenarios.
- The literals against the contexts' catalogs:
  - the templates against `CarePlanTemplateCatalog`;
  - the codes, units and limits against monitoring's observation types and rules;
  - the outcomes against `CaseOutcome`.
- The readings against monitoring's `RuleCatalog`: they raise exactly the planned episodes.
- The batches, the reset's table selection and statement, and the settings.
- Properties (CsCheck, #113), for any seed, a day from 2026 to 2035 and 0 to 120 generated patients:
  - the dataset is deterministic;
  - every discharge date is in the past, within the history;
  - every case has exactly one care plan, the template intake selects, and keeps it active unless its end cancels it;
  - every reading lies between discharge and today, is a measurement monitoring accepts, and the readings raise exactly
    the planned alerts;
  - milestones are completed or skipped only once due, and appointments are in the future;
  - outcomes carry their reasons, every case has its fixed id, and the generated free text is visibly synthetic;
  - the batches partition the readings, each case in one batch.

  A failure prints a seed; add it as `seed:` to the property to replay the case.

`tests/CareBridge.AppHost.Tests` checks the resource and the job (`AppHostDemoResetModelTests`) and the connection budget.
`tests/Identity.Integration.Tests` gets the client's tokens from the real realm.
