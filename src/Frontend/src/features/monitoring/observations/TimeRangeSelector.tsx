import {
  observationRangeLabels,
  observationRanges,
} from "@/features/monitoring/observations/observation-range";
import type { ObservationRange } from "@/features/monitoring/observations/observation-range";
import { Button } from "@/shared/ui/button";

interface TimeRangeSelectorProps {
  value: ObservationRange;
  onChange: (range: ObservationRange) => void;
}

/**
 * The time range of the charts: toggle buttons in a labelled group, the chosen one pressed (`aria-pressed`), like the
 * case list's status filter. The range is a search param (`?range=48h`), so the page passes it in and navigates on a
 * change.
 */
export function TimeRangeSelector({ value, onChange }: TimeRangeSelectorProps) {
  return (
    <div
      role="group"
      aria-label="Time range"
      className="flex flex-wrap items-center gap-1"
    >
      {observationRanges.map((range) => (
        <Button
          key={range}
          type="button"
          size="sm"
          variant={range === value ? "default" : "outline"}
          aria-pressed={range === value}
          onClick={() => {
            onChange(range);
          }}
        >
          {observationRangeLabels[range]}
        </Button>
      ))}
    </div>
  );
}
