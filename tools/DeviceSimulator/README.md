# Device simulator

A .NET worker that plays remote-monitoring devices for the demo caseload (#73). It runs scripted scenarios for four
synthetic patients and sends their readings to the monitoring context's batch API, with its own client credentials
identity, so the dashboards and, from #72 on, the alerts have live data to show.

Synthetic data only (ADR-010). The patients are the demo caseload of [Demo data](../../docs/developer/demo-data.md),
and every value stays inside monitoring's plausible ranges.

## Run it

The AppHost adds it in run mode as the resource `device-simulator`, **opt-in**:

- `aspire run` shows it in the dashboard as *Not started*. Press its **Start** button to begin the feed and **Stop**
  to end it.
- `aspire run -- --AppHost:StartDeviceSimulator=true` (or `AppHost__StartDeviceSimulator=true`) starts it with
  everything else.

Why opt-in (`WithExplicitStart`) and not always on: a plain `aspire run`, the AppHost tests and the end-to-end smoke
tests should not get a stream of extra readings (about five a second at the default speed) or wait for one more
resource. The demo is still one click away, and the switch exists for a demo that should start live. It starts after
`monitoring` and `keycloak` are healthy.

It is not in the publish model: nothing deploys it to Azure. Its container image, `carebridge-device-simulator`, is
built and pushed to GHCR like the others ([Container images](../../docs/deployment/container-images.md)).

The readings land within seconds of the start: the first tick takes sample 0 of every patient and sends it in one batch.
`AppHostSmokeTests` checks that the first batch is stored within two minutes. Alerts in two minutes need the alert
engine (#72); until then the readings show in the monitoring API and its events.

## Scenarios

Scenarios are data (`Scenarios/DemoPatients.cs`): per patient, a set of signals, each with a baseline, a noise amplitude
and linear ramps, and gaps in which no reading is taken. Every scenario lasts 72 hours of scenario time and then starts
again from the baseline.

| Patient | Case id | Scenario | Readings |
|---|---|---|---|
| `PT-900001`, heart failure | `0190d000-0000-7000-8000-000000900001` | `deteriorating-heart-failure` | Flat for 6 h. Weight 84.8 kg (±0.15) climbs 2.6 kg over the next 48 h, above the trend rule of #70 (more than 2 kg in 48 h) even with the scale's noise. From hour 42 the heart rate rises from 76 to 106 /min and SpO2 falls from 96 % to 89 %, below 94 % and then below 90 %. Blood pressure steady. |
| `PT-900002`, COPD | `...900002` | `stable` | SpO2 96 % (±1.4), heart rate 84 /min (±4). |
| `PT-900003`, after surgery | `...900003` | `stable` | Temperature 36.8 Cel (±0.3), heart rate, blood pressure. |
| `PT-900004`, type 2 diabetes | `...900004` | `missed-readings` | Glucose 150 mg/dL (±25), weight 96 kg. Nothing from hour 18 to 42 and from 54 to 60. |

The stable patients stay inside the alert thresholds of the threshold catalog (`tests/AcceptanceCases/caregap/threshold-evaluator.json`),
so only `PT-900001` should alert.

**Deterministic.** A reading depends only on the seed, the sample interval and the sample number: the noise comes from
a counter-based generator (SplitMix64 over the seed, the patient, the LOINC code and the sample), not from a random
number generator or the clock. The same seed gives the same readings, however they are batched. The values are rounded
to the device's decimals and clamped to the plausible range.

## Rate

Scenario time runs `SpeedFactor` times faster than real time from the moment the simulator starts. Sample `n` of
every patient is due after `n × SampleInterval` of scenario time, and its readings carry the real time at which they
fall due as `effectiveAt`, so no reading is ever in the future.

| Setting (`DeviceSimulator:*`) | Default | Meaning |
|---|---|---|
| `MonitoringBaseAddress` | `https+http://monitoring` | The monitoring API through Aspire service discovery. The simulator calls it directly, not through the BFF. |
| `Seed` | `73` | The noise seed. |
| `SampleInterval` | `02:00:00` | Scenario time between two readings of a patient: the readings per patient per interval. |
| `SpeedFactor` | `2880` | Scenario time per real time. At 2880, 48 h of scenario time pass in one minute and a sample falls due every 2.5 s. `1` plays in real time. |
| `BatchInterval` | `00:00:05` | How often it sends what fell due. |
| `MaxBatchSize` | `500` | Readings per request, at most the batch API's limit. |
| `MaxPendingReadings` | `10000` | Readings kept while monitoring is unreachable; the oldest beyond it are dropped. |

At the defaults the heart-failure story takes 90 seconds: the weight threshold is crossed about 70 seconds after the
start. The AppHost passes only the identity and service discovery, so change the rate in
`tools/DeviceSimulator/appsettings.json`, for example `"SpeedFactor": 720` for a 6-minute story. The settings are
checked at start-up; an invalid one stops the simulator with a message that names it.

## Identity

The simulator signs in as itself, never as a persona and never through the BFF (ADR-018 §3, #73):

- Keycloak client `carebridge-device-simulator`: confidential, client credentials grant only, a service account
  (`sub` `synthetic-device-simulator`), `fullScopeAllowed` off.
- Its service account holds one role, the client role `Observations.Ingest` of `carebridge-monitoring`, which the realm
  puts in the `roles` claim. Its tokens are for the `carebridge-monitoring` audience only.
- In code that role grants `observations.record` and nothing else (`ApplicationRolePermissions` in the security
  building block). It can record readings and read none.
- Monitoring trusts the client besides the BFF: the AppHost sets `CareBridge:Security:MachineClients`
  (`TrustMachineClient`). The security building block accepts such a token only if it carries application roles only.
- The client secret is a generated secret parameter, `keycloak-device-simulator-secret`, passed to Keycloak (the realm
  file reads `${CAREBRIDGE_DEVICE_SIMULATOR_CLIENT_SECRET}`) and to the simulator (`CareBridge__ClientCredentials__ClientSecret`).
  It is never in a tracked file.

The token client (`Identity/ClientCredentialsTokenClient.cs`) reads the realm's discovery document once, posts the
client credentials to its token endpoint, caches the token until a minute before it expires and drops it after a
`401`. In Azure the same flow would use an Entra app registration with an application permission; see
[infra/entra/README.md](../../infra/entra/README.md#device-simulator-not-created).

## Resilience

- The HTTP clients use ServiceDefaults' standard resilience handler (retries with backoff, circuit breaker, timeouts)
  and service discovery. The token handler sits inside it, so a retry sends the same request.
- Every batch gets a fresh `Idempotency-Key`. A batch that failed for a passing reason (`401`, `408`, `409`, `429`,
  `5xx`, no connection) is sent again on the next tick with the same key and the same readings, and nothing newer is
  sent before it. A batch that monitoring stored but whose answer was lost is replayed, not stored twice.
- A batch refused for good (`400`, `403`, `413`, `422`) is logged as an error and dropped.
- Nothing stops the worker: monitoring or Keycloak being down only delays the readings.

Metrics on the `CareBridge.DeviceSimulator` meter: `carebridge.simulator.readings` and `carebridge.simulator.batches`,
by `carebridge.simulator.outcome` (`Stored`, `Retry`, `Rejected`, `Dropped`).

## Tests

```bash
dotnet test tests/DeviceSimulator.Tests            # Docker for the [IntegrationFact] tests
```

- Scenarios: the same seed gives the same readings; the heart-failure weight gains more than 2 kg within 48 hours and
  the heart rate and SpO2 follow; every reading is inside the plausible ranges (copied from monitoring as test data);
  the stable patients stay inside the alert thresholds; nothing arrives in the gaps.
- The run, the batch client, the token client and the settings.
- Integration: the simulator's own host (ServiceDefaults, resilience, token handler) posts to the real Monitoring API
  on PostgreSQL. The readings land, a retry with the same key stores them once, and a token without the role gets
  `403`.
- `tests/Identity.Integration.Tests` gets the client's token from the real realm and checks its claims;
  `tests/CareBridge.AppHost.Tests` checks the resource and, in the smoke test, that the first batch is stored.
