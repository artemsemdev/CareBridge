/**
 * Synthetic data only (ADR-010): generated patient references, no names, values computed from a random number in the
 * normal ranges of monitoring's rule catalog (src/Contexts/Monitoring/README.md, "Threshold rules"), so the load raises
 * no alert of its own. Only the probes send an abnormal reading, on purpose.
 */

const randomInt = (min, max) =>
  min + Math.floor(Math.random() * (max - min + 1));

/** A patient reference no other run uses: `PT-5` and nine random digits (the demo seed uses PT-9000xx, the E2E PT-1). */
export function patientRef() {
  return `PT-5${String(randomInt(0, 999_999_999)).padStart(9, "0")}`;
}

/** Discharge diagnoses with a care-plan template each: heart failure, COPD and type 2 diabetes (the general plan). */
const diagnoses = ["I50.9", "J44.1", "E11.9"];

/** The ISO date some days before today (UTC, the API's clock). */
function daysAgo(days) {
  const date = new Date(Date.now() - days * 24 * 60 * 60 * 1000);
  return date.toISOString().slice(0, 10);
}

/** The intake of a case discharged in the last three weeks. */
export function caseIntake() {
  return {
    patientRef: patientRef(),
    primaryDiagnosis: diagnoses[randomInt(0, diagnoses.length - 1)],
    dischargeDate: daysAgo(randomInt(0, 20)),
  };
}

/** The vital signs a home-monitoring kit sends together, each inside its rule's normal range. */
const vitalSigns = [
  { code: "8867-4", unit: "/min", min: 58, max: 96, decimals: 0 }, // heart rate: alerts below 50 and above 120
  { code: "59408-5", unit: "%", min: 95, max: 99, decimals: 0 }, // SpO2: alerts below 94
  { code: "8480-6", unit: "mm[Hg]", min: 108, max: 134, decimals: 0 }, // systolic: alerts above 140
  { code: "8462-4", unit: "mm[Hg]", min: 66, max: 86, decimals: 0 }, // diastolic: alerts above 90
];

/** The readings of one batch: `size` readings, four vital signs per patient, for patients picked from `caseIds`. */
export function readingBatch(caseIds, size) {
  const items = [];
  while (items.length < size) {
    const caseId = caseIds[randomInt(0, caseIds.length - 1)];
    // Taken in the last minute: a gateway forwards what its devices measured since its last call.
    const effectiveAt = new Date(
      Date.now() - randomInt(0, 60_000),
    ).toISOString();
    for (const sign of vitalSigns) {
      if (items.length === size) {
        break;
      }
      items.push({
        caseId,
        code: sign.code,
        unit: sign.unit,
        value: randomInt(sign.min, sign.max),
        effectiveAt,
        source: "device",
      });
    }
  }
  return { items };
}

/** The probe's abnormal reading: a heart rate of 135 /min, High under `threshold.heart-rate` (above 120). */
export function abnormalReading(caseId) {
  return {
    items: [
      {
        caseId,
        code: "8867-4",
        unit: "/min",
        value: 135,
        effectiveAt: new Date().toISOString(),
        source: "device",
      },
    ],
  };
}

/** A random W3C span id (16 hex digits), for a `traceparent` header. */
export function spanId() {
  let id = "";
  for (let i = 0; i < 16; i++) {
    id += randomInt(0, 15).toString(16);
  }
  return id;
}
