import { formatReadingTime } from "@/features/monitoring/components/format";
import {
  formatValue,
  severityLabels,
} from "@/features/monitoring/components/grading";
import type { ReadingSummary } from "@/features/monitoring/components/grading";
import type { ObservationTypeResponse } from "@/shared/api/generated/monitoring";

/**
 * The text alternative of a vitals chart: what a sighted reader takes from it at a glance, in sentences. The latest
 * reading (and its severity when it is abnormal), how many readings over the range and between which values, and how
 * many are abnormal, by severity. A type without threshold bands says how it is followed instead.
 *
 * "Latest: 142 mm[Hg] on 3 Dec 2026, 08:00 UTC (medium). 12 readings in the last 7 days, from 118 to 142 mm[Hg].
 * 2 abnormal: 1 high, 1 medium."
 */
export function describeChart(
  type: ObservationTypeResponse,
  summary: ReadingSummary,
  rangeLabel: string,
): string {
  const { latest, minimum, maximum, count, abnormal } = summary;
  const unit = type.unit;
  const latestGrade =
    latest.grade === null
      ? ""
      : ` (${severityLabels[latest.grade.severity].toLowerCase()})`;
  const sentences = [
    `Latest: ${formatValue(latest.value)} ${unit} on ${formatReadingTime(latest.reading.effectiveAt)}${latestGrade}.`,
    count === 1
      ? `1 reading in the last ${rangeLabel}.`
      : `${String(count)} readings in the last ${rangeLabel}, from ${formatValue(minimum)} to ${formatValue(maximum)} ${unit}.`,
  ];
  if (type.thresholdRule === null) {
    const trends = type.trendRules.map((rule) => rule.title).join("; ");
    sentences.push(
      trends === ""
        ? "No threshold bands apply to this type."
        : `No threshold bands apply; the trend is checked: ${trends}.`,
    );
  } else if (abnormal.length === 0) {
    sentences.push("None abnormal.");
  } else {
    const total = abnormal.reduce((sum, item) => sum + item.count, 0);
    const bySeverity = abnormal
      .map(
        (item) =>
          `${String(item.count)} ${severityLabels[item.severity].toLowerCase()}`,
      )
      .join(", ");
    sentences.push(`${String(total)} abnormal: ${bySeverity}.`);
  }
  return sentences.join(" ");
}
