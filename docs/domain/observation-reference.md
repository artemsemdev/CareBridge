# Observation reference: LOINC codes, UCUM units, ranges and alert thresholds

The observation types the monitoring context accepts, the unit each is recorded in, the values it refuses as
implausible, and the readings that raise an alert at each severity. Every value here is copied from the code and the
rule definition files of the [monitoring context](../../src/Contexts/Monitoring/README.md); the
[sources](#sources) section names the file for each column. `ObservationReferenceDocTests`
(`tests/Monitoring.Domain.Tests/Rules`) parses the tables of this page and fails when they no longer match the code
and the configuration, so a change to a rule or a range must update this page in the same pull request.

The limits are a portfolio reference implementation's, not clinical guidance. Each rule file's `basis` says where its
limits come from: the v0.6 care-gap engine for most of them, heart-failure self-care guidance for the weight-gain
trend, and a new set for diastolic pressure that is pending clinical review.

## How to read the table

- **Plausible range**: bounds included. A value outside it is a device artefact or a typing error and is refused at
  ingestion with a `400` field error on `value`; it is never stored or graded. The unit must be the UCUM code shown,
  exactly and case-sensitive (`mmHg`, `bpm`, `°C` and `cel` are refused).
- **No-alert range**: the values a threshold rule never raises an alert for, bounds included: from the highest `below`
  limit (or the plausible minimum) to the lowest `above` limit (or the plausible maximum). The API returns it as the
  threshold rule's `normalRange` (`GET /api/v1/observation-types`).
- **Severity columns**: `> 140` means strictly above 140 (140 itself raises nothing), `< 94` strictly below 94. When
  bands nest, the most severe band that contains the value wins: a systolic pressure of 185 is Critical, not Medium.
- **Trend criteria**: `rise > 2 in 48 h` means the latest weight minus the lowest weight of the case within the 48
  hours before it (both ends included, by effective time) is more than 2 kg. When both criteria are met at one reading,
  the more severe wins.
- **—**: no rule raises an alert of that severity for the type. No shipped rule uses `Low`.

## Observation types and thresholds

| Observation type (LOINC display) | LOINC code | UCUM unit | Plausible range | No-alert range | Low | Medium | High | Critical | Rule |
|---|---|---|---|---|---|---|---|---|---|
| Heart rate | `8867-4` | `/min` | 20 to 300 | 50 to 120 | — | — | > 120 or < 50 | — | `threshold.heart-rate` v1 |
| Systolic blood pressure | `8480-6` | `mm[Hg]` | 40 to 300 | 40 to 140 | — | > 140 | > 160 | > 180 | `threshold.systolic-blood-pressure` v1 |
| Diastolic blood pressure | `8462-4` | `mm[Hg]` | 20 to 200 | 20 to 90 | — | > 90 | > 100 | > 120 | `threshold.diastolic-blood-pressure` v1 |
| Oxygen saturation in Arterial blood by Pulse oximetry | `59408-5` | `%` | 50 to 100 | 94 to 100 | — | — | < 94 | < 90 | `threshold.oxygen-saturation` v1 |
| Body weight | `29463-7` | `kg` | 20 to 350 | — | — | rise > 2.5 in 168 h | rise > 2 in 48 h | — | `trend.weight-gain` v1 |
| Glucose [Mass/volume] in Blood | `2339-0` | `mg/dL` | 20 to 600 | 70 to 300 | — | — | > 300 or < 70 | — | `threshold.blood-glucose` v1 |
| Body temperature | `8310-5` | `Cel` | 30 to 45 | 30 to 38.5 | — | > 38.5 | — | — | `threshold.body-temperature` v1 |

Body weight has no threshold rule: an absolute weight says nothing on its own, so its only rule is the trend (the
7-day criterion is 168 hours in the rule file). Every value has at most 2 decimal places.

## Alerts that no reading raises

| Alert | Severity | Rule |
|---|---|---|
| Missed care-plan milestone (`missedMilestone`) | High | `MissedMilestoneAlertPolicy` |
| Missed readings | — | none |

- **Missed milestones.** Care-management decides that a milestone is missed: its milestone scheduler marks a due
  milestone missed once its due date is more than `CareManagement:MilestoneScheduler:GracePeriodDays` (2 days by default,
  `src/Contexts/CareManagement/CareManagement.Api/appsettings.json`) in the past, and publishes `milestone-missed`.
  Monitoring raises one alert per missed milestone, always High, whatever the milestone.
- **Missed readings.** No rule detects a gap in a case's readings. The device simulator's `missed-readings` scenario
  (`PT-900004`) leaves gaps in its readings, and they raise no alert.

## Alert lifecycle settings

| Setting | Value | Meaning |
|---|---|---|
| `Monitoring:Alerts:CriticalAcknowledgementSla` | `00:15:00` | A Critical alert still open (unacknowledged) this long after it was raised is escalated. Other severities never escalate. |
| `Monitoring:Alerts:DeduplicationWindow` | `1.00:00:00` | A hit of the same rule for the same case within this window of the case's open alert is a repeat of that alert, not a new one. |

Unlike the thresholds, these are options: a deployment can change them through configuration. The rule thresholds
cannot be overridden by configuration; changing one is a new version of its rule file.

## Sources

| Part | Source |
|---|---|
| Observation types: LOINC code, display, UCUM unit, plausible range | `src/Contexts/Monitoring/Monitoring.Domain/Observations/ObservationType.cs` |
| Unit and range checks, at most 2 decimal places | `src/Contexts/Monitoring/Monitoring.Domain/Observations/Measurement.cs` |
| Threshold bands and the no-alert range | `src/Contexts/Monitoring/Monitoring.Domain/Rules/Definitions/threshold.*.v1.json`, evaluated by `Rules/ThresholdRule.cs` |
| Weight-gain criteria | `src/Contexts/Monitoring/Monitoring.Domain/Rules/Definitions/trend.weight-gain.v1.json`, evaluated by `Rules/TrendRule.cs` |
| Severities | `src/Contexts/Monitoring/Monitoring.Domain/Rules/Severity.cs` |
| Missed-milestone severity | `src/Contexts/Monitoring/Monitoring.Domain/Alerts/MissedMilestoneAlertPolicy.cs` |
| Missed-milestone grace period (care-management) | `src/Contexts/CareManagement/CareManagement.Api/Features/AdvanceMilestones/MilestoneSchedulerOptions.cs` and its `appsettings.json` |
| Alert lifecycle settings | `src/Contexts/Monitoring/Monitoring.Api/appsettings.json`, bound to `Features/RaiseAlerts/AlertOptions.cs` |
| The rule definition format | `src/Contexts/Monitoring/Monitoring.Domain/Rules/Definitions/rule-definition.schema.json` and the monitoring README, "Rules" |

## Terminology checks

Checked on 2026-12-05. loinc.org refuses automated requests, so the LOINC codes were checked against the LOINC table
served by the NLM Clinical Tables API (`clinicaltables.nlm.nih.gov/api/loinc_items/v3`), and the units against the NLM
UCUM validation service (`ucum.nlm.nih.gov/ucum-service`).

- **LOINC.** All seven codes exist, and each display above is the code's LOINC long common name.
- **UCUM.** `/min`, `mm[Hg]`, `%`, `kg`, `mg/dL` and `Cel` are valid UCUM codes; the display units the context refuses
  (`mmHg`, `bpm`, `cel`) are not. The units are the ones the FHIR R4 vital-signs profiles use.

Three codings are correct but need care in the FHIR export (#115,
[monitoring README](../../src/Contexts/Monitoring/README.md#fhir-export-observation)):

- **Oxygen saturation, `59408-5`.** The context codes SpO2 as pulse oximetry, which every reading is. The FHIR R4
  base vital-signs profile requires `2708-6` (oxygen saturation in arterial blood); US Core's pulse-oximetry profile
  carries both codings. The export adds `2708-6` as a second coding.
- **Blood glucose, `2339-0`.** "Glucose [Mass/volume] in Blood" does not name the specimen or method. Home meters
  measure capillary blood, for which LOINC has the more specific `41653-7` (Glucose [Mass/volume] in Capillary blood
  by Glucometer). Changing the code would change the stored code of every reading and the rule files' `observationCode`.
  The export keeps `2339-0`, with the category `laboratory`.
- **Blood pressure, `8480-6` and `8462-4`.** The context stores systolic and diastolic pressure as two observations.
  FHIR models them as two components of one blood-pressure panel (`85354-9`). The export keeps two observations and
  declares no profile.
