// Test-only: synthetic Monitoring data (ADR-010). The catalog is written out here from the monitoring README ("Observation
// types", "Threshold rules", "The weight-gain trend") rather than taken from the screen, so the tests check the screen's
// grading against an independent copy of the bands. Ids are fixed UUIDs and times are fixed, relative to
// `fixtureNow`, so tests and stories are deterministic.
import type {
  ObservationResponse,
  ObservationTypeResponse,
  Severity,
  ThresholdBandResponse,
} from "@/shared/api/generated/monitoring";

/** The clock of the tests and stories: the care-management fixtures' "today" at 10:00 UTC. */
export const fixtureNow = "2026-12-03T10:00:00.000Z";

/** The case the default readings belong to: care-management's case 1 (`caseId(1)`). */
export const fixtureCaseId = "019ae0d4-0000-7000-8000-000000000001";

function band(
  severity: Severity,
  direction: "above" | "below",
  limit: number,
  title: string,
): ThresholdBandResponse {
  return { severity, direction, limit, title };
}

/** The observation catalog as `GET /v1/observation-types` returns it (v1 of every rule). */
export const observationCatalog: ObservationTypeResponse[] = [
  {
    code: "8867-4",
    display: "Heart rate",
    unit: "/min",
    plausibleRange: { minimum: 20, maximum: 300 },
    thresholdRule: {
      id: "threshold.heart-rate",
      version: 1,
      title: "Heart rate outside 50 to 120 /min",
      normalRange: { minimum: 50, maximum: 120 },
      bands: [
        band("high", "above", 120, "High heart rate"),
        band("high", "below", 50, "Low heart rate"),
      ],
    },
    trendRules: [],
  },
  {
    code: "8480-6",
    display: "Systolic blood pressure",
    unit: "mm[Hg]",
    plausibleRange: { minimum: 40, maximum: 300 },
    thresholdRule: {
      id: "threshold.systolic-blood-pressure",
      version: 1,
      title: "Systolic blood pressure above 140 mm[Hg]",
      normalRange: { minimum: 40, maximum: 140 },
      bands: [
        band("critical", "above", 180, "Critical systolic blood pressure"),
        band("high", "above", 160, "High systolic blood pressure"),
        band("medium", "above", 140, "Elevated systolic blood pressure"),
      ],
    },
    trendRules: [],
  },
  {
    code: "8462-4",
    display: "Diastolic blood pressure",
    unit: "mm[Hg]",
    plausibleRange: { minimum: 20, maximum: 200 },
    thresholdRule: {
      id: "threshold.diastolic-blood-pressure",
      version: 1,
      title: "Diastolic blood pressure above 90 mm[Hg]",
      normalRange: { minimum: 20, maximum: 90 },
      bands: [
        band("critical", "above", 120, "Critical diastolic blood pressure"),
        band("high", "above", 100, "High diastolic blood pressure"),
        band("medium", "above", 90, "Elevated diastolic blood pressure"),
      ],
    },
    trendRules: [],
  },
  {
    code: "59408-5",
    display: "Oxygen saturation in Arterial blood by Pulse oximetry",
    unit: "%",
    plausibleRange: { minimum: 50, maximum: 100 },
    thresholdRule: {
      id: "threshold.oxygen-saturation",
      version: 1,
      title: "Oxygen saturation below 94 %",
      normalRange: { minimum: 94, maximum: 100 },
      bands: [
        band("critical", "below", 90, "Critical oxygen saturation"),
        band("high", "below", 94, "Low oxygen saturation"),
      ],
    },
    trendRules: [],
  },
  {
    code: "29463-7",
    display: "Body weight",
    unit: "kg",
    plausibleRange: { minimum: 20, maximum: 350 },
    thresholdRule: null,
    trendRules: [
      {
        id: "trend.weight-gain",
        version: 1,
        title: "Weight gain of more than 2 kg in 48 hours or 2.5 kg in 7 days",
        criteria: [
          {
            severity: "high",
            windowHours: 48,
            riseAbove: 2,
            title: "Weight gain of more than 2 kg in 48 hours",
          },
          {
            severity: "medium",
            windowHours: 168,
            riseAbove: 2.5,
            title: "Weight gain of more than 2.5 kg in 7 days",
          },
        ],
      },
    ],
  },
  {
    code: "2339-0",
    display: "Glucose [Mass/volume] in Blood",
    unit: "mg/dL",
    plausibleRange: { minimum: 20, maximum: 600 },
    thresholdRule: {
      id: "threshold.blood-glucose",
      version: 1,
      title: "Blood glucose outside 70 to 300 mg/dL",
      normalRange: { minimum: 70, maximum: 300 },
      bands: [
        band("high", "above", 300, "High blood glucose"),
        band("high", "below", 70, "Low blood glucose"),
      ],
    },
    trendRules: [],
  },
  {
    code: "8310-5",
    display: "Body temperature",
    unit: "Cel",
    plausibleRange: { minimum: 30, maximum: 45 },
    thresholdRule: {
      id: "threshold.body-temperature",
      version: 1,
      title: "Body temperature above 38.5 Cel",
      normalRange: { minimum: 30, maximum: 38.5 },
      bands: [band("medium", "above", 38.5, "Elevated body temperature")],
    },
    trendRules: [],
  },
];

/** The catalog entry of a code; throws for a code the catalog does not have. */
export function catalogType(code: string): ObservationTypeResponse {
  const type = observationCatalog.find((candidate) => candidate.code === code);
  if (type === undefined) {
    throw new Error(`No observation type ${code} in the test catalog.`);
  }
  return type;
}

/** A fixed, valid UUID for observation `n`. */
export function observationId(n: number): string {
  return `019ad6f2-0000-7000-8000-${String(n).padStart(12, "0")}`;
}

/** The ISO time `hours` before `fixtureNow`. */
export function hoursAgo(hours: number, now: string = fixtureNow): string {
  return new Date(Date.parse(now) - hours * 60 * 60 * 1000).toISOString();
}

let nextId = 1;

/** An observation as the API returns it: `n`, a code, a value and how many hours before `fixtureNow` it was taken. */
export function buildObservation(
  code: string,
  value: number,
  hoursBefore: number,
  overrides: Partial<ObservationResponse> = {},
): ObservationResponse {
  const type = catalogType(code);
  const effectiveAt = hoursAgo(hoursBefore);
  return {
    id: observationId(nextId++),
    caseId: fixtureCaseId,
    code,
    display: type.display,
    value,
    unit: type.unit,
    effectiveAt,
    source: "device",
    recordedAt: effectiveAt,
    ...overrides,
  };
}

/** Readings newest first, as the API orders them (by effective time, then id). */
export function newestFirst(
  readings: readonly ObservationResponse[],
): ObservationResponse[] {
  return readings.toSorted(
    (a, b) =>
      Date.parse(b.effectiveAt) - Date.parse(a.effectiveAt) ||
      b.id.localeCompare(a.id),
  );
}

/** A heart rate series every 12 hours over `days` days, with `abnormal` (value, hours before now) readings mixed in. */
export function heartRateSeries(
  days: number,
  abnormal: readonly [number, number][] = [],
): ObservationResponse[] {
  const normal = Array.from({ length: days * 2 }, (_, index) =>
    buildObservation("8867-4", 68 + ((index * 7) % 15), index * 12 + 2),
  );
  return newestFirst([
    ...normal,
    ...abnormal.map(([value, hours]) =>
      buildObservation("8867-4", value, hours),
    ),
  ]);
}

/**
 * The default readings of case 1, the heart-failure demo patient's last week: a morning weight that rises 2.2 kg over
 * the last 48 hours, blood pressure with one elevated and one high systolic reading, and a heart rate with one high
 * reading. Abnormal per the bands: systolic 148 (medium) and 166 (high), heart rate 128 (high).
 */
export const sampleReadings: readonly ObservationResponse[] = newestFirst([
  ...[82.4, 82.6, 82.4, 82.6, 83.5, 84.8, 85.7].map((weight, day) =>
    buildObservation("29463-7", weight, (6 - day) * 24 + 2, {
      source: "manual",
    }),
  ),
  ...[124, 131, 128, 148, 135, 166, 138].map((systolic, day) =>
    buildObservation("8480-6", systolic, (6 - day) * 24 + 2),
  ),
  ...[78, 74, 81, 77, 128, 83, 79].map((rate, day) =>
    buildObservation("8867-4", rate, (6 - day) * 24 + 2),
  ),
]);
