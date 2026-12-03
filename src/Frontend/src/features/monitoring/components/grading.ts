import type {
  ObservationResponse,
  Severity,
  ThresholdBandResponse,
  ThresholdRuleResponse,
} from "@/shared/api/generated/monitoring";
import type { StatusTone } from "@/shared/ui/status-badge";

/**
 * How the screen grades a reading against its type's threshold bands, exactly as the monitoring README's "Threshold
 * rules" describe the rules engine: a band holds the values strictly beyond its limit (`above: 140` is 140.01 and up,
 * so the limit itself is normal), and when bands nest, the most severe band that holds the value wins. The bands come
 * from `GET /v1/observation-types`; nothing here knows a limit.
 */

/** A number the API sends as a JSON number or, for large values, as a numeric string. */
export function toNumber(value: number | string): number {
  return typeof value === "number" ? value : Number(value);
}

/** The severities, least severe first. */
export const severities = [
  "low",
  "medium",
  "high",
  "critical",
] as const satisfies readonly Severity[];

export const severityLabels: Record<Severity, string> = {
  low: "Low",
  medium: "Medium",
  high: "High",
  critical: "Critical",
};

/** The status tone of each severity (`StatusBadge`, the `status-*` tokens). */
export const severityTones: Record<Severity, StatusTone> = {
  low: "info",
  medium: "medium",
  high: "high",
  critical: "critical",
};

export function severityRank(severity: Severity): number {
  return severities.indexOf(severity);
}

/** True when the band holds the value: strictly beyond its limit. */
export function bandContains(
  band: ThresholdBandResponse,
  value: number,
): boolean {
  const limit = toNumber(band.limit);
  return band.direction === "above" ? value > limit : value < limit;
}

/** The band an abnormal reading falls in, and so its severity. */
export interface ReadingGrade {
  severity: Severity;
  band: ThresholdBandResponse;
}

/**
 * The grade of a value: the most severe band that holds it, or `null` for a normal value or a type without a
 * threshold rule (body weight, which only a trend rule follows).
 */
export function gradeReading(
  value: number,
  rule: ThresholdRuleResponse | null,
): ReadingGrade | null {
  let worst: ThresholdBandResponse | undefined;
  for (const band of rule?.bands ?? []) {
    if (
      bandContains(band, value) &&
      (worst === undefined ||
        severityRank(band.severity) > severityRank(worst.severity))
    ) {
      worst = band;
    }
  }
  return worst === undefined ? null : { severity: worst.severity, band: worst };
}

/** A band's values in words: "above 120 /min", "below 90 %". */
export function describeBand(
  band: ThresholdBandResponse,
  unit: string,
): string {
  return `${band.direction} ${formatValue(toNumber(band.limit))} ${unit}`;
}

const valueFormat = new Intl.NumberFormat("en-GB", {
  maximumFractionDigits: 2,
  useGrouping: false,
});

/** A reading's value for display: up to 2 decimals, as the API stores it ("72", "37.5", "82.45"). */
export function formatValue(value: number): string {
  return valueFormat.format(value);
}

/** A reading with its value as a number and its grade. */
export interface GradedReading {
  reading: ObservationResponse;
  value: number;
  grade: ReadingGrade | null;
}

export function gradeReadings(
  readings: readonly ObservationResponse[],
  rule: ThresholdRuleResponse | null,
): GradedReading[] {
  return readings.map((reading) => {
    const value = toNumber(reading.value);
    return { reading, value, grade: gradeReading(value, rule) };
  });
}

/** What the text alternative of a chart says: the latest reading, the range of the values and the abnormal ones. */
export interface ReadingSummary {
  latest: GradedReading;
  minimum: number;
  maximum: number;
  count: number;
  /** The abnormal readings per severity, most severe first; empty when every reading is normal. */
  abnormal: { severity: Severity; count: number }[];
}

/** Summarizes graded readings given newest first, or `undefined` when there are none. */
export function summarizeReadings(
  graded: readonly GradedReading[],
): ReadingSummary | undefined {
  const [latest] = graded;
  if (latest === undefined) {
    return undefined;
  }
  const values = graded.map((item) => item.value);
  const counts = new Map<Severity, number>();
  for (const { grade } of graded) {
    if (grade !== null) {
      counts.set(grade.severity, (counts.get(grade.severity) ?? 0) + 1);
    }
  }
  return {
    latest,
    minimum: Math.min(...values),
    maximum: Math.max(...values),
    count: graded.length,
    abnormal: severities.toReversed().flatMap((severity) => {
      const count = counts.get(severity);
      return count === undefined ? [] : [{ severity, count }];
    }),
  };
}
