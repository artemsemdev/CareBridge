import {
  describeBand,
  severityLabels,
  severityRank,
} from "@/features/monitoring/components/grading";
import { ReadingMarkIcon } from "@/features/monitoring/components/ReadingMark";
import type {
  ObservationTypeResponse,
  Severity,
} from "@/shared/api/generated/monitoring";

/**
 * The key of a chart: the mark of a normal reading and, for each severity of the type's bands, its mark and its
 * values in words ("High: above 120 /min or below 50 /min"). The shapes and the words carry the meaning, not the colour.
 */
export function ChartLegend({ type }: { type: ObservationTypeResponse }) {
  const bySeverity = new Map<Severity, string[]>();
  for (const band of type.thresholdRule?.bands ?? []) {
    bySeverity.set(band.severity, [
      ...(bySeverity.get(band.severity) ?? []),
      describeBand(band, type.unit),
    ]);
  }
  const entries = [...bySeverity.entries()].toSorted(
    ([a], [b]) => severityRank(a) - severityRank(b),
  );

  return (
    <ul
      aria-label={`${type.display} chart key`}
      className="flex flex-wrap gap-x-4 gap-y-1 text-xs text-muted-foreground"
    >
      <li className="flex items-center gap-1.5">
        <ReadingMarkIcon severity={null} />
        {type.thresholdRule === null ? "Reading" : "Normal reading"}
      </li>
      {entries.map(([severity, bands]) => (
        <li key={severity} className="flex items-center gap-1.5">
          <ReadingMarkIcon severity={severity} />
          {severityLabels[severity]}: {bands.join(" or ")}
        </li>
      ))}
    </ul>
  );
}
