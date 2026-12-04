import {
  dashboardRangeLabels,
  dashboardRanges,
} from "@/features/insights/dashboard/dashboard-range";
import type { DashboardRange } from "@/features/insights/dashboard/dashboard-range";
import { Button } from "@/shared/ui/button";

interface RangeSelectorProps {
  value: DashboardRange;
  onChange: (range: DashboardRange) => void;
}

/**
 * The charts' date range: toggle buttons in a labelled group, the chosen one pressed (`aria-pressed`), like the
 * Observations tab's time range. The range is a search param (`?range=7d`), so the page passes it in and navigates on a
 * change.
 */
export function RangeSelector({ value, onChange }: RangeSelectorProps) {
  return (
    <div
      role="group"
      aria-label="Date range"
      className="flex flex-wrap items-center gap-1"
    >
      {dashboardRanges.map((range) => (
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
          {dashboardRangeLabels[range]}
        </Button>
      ))}
    </div>
  );
}
