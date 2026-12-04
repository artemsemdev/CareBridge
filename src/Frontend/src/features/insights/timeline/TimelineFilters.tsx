import {
  timelineCategories,
  timelineCategoryLabels,
} from "@/features/insights/timeline/timeline-categories";
import type { TimelineCategory } from "@/shared/api/generated/insights";
import { Button } from "@/shared/ui/button";

interface TimelineFiltersProps {
  /** The categories chosen; none means every category. */
  categories: readonly TimelineCategory[];
  onChange: (categories: TimelineCategory[]) => void;
}

/**
 * The timeline's category filter: toggle buttons (`aria-pressed`) in a labelled group, any number of them, and "All"
 * when none is chosen, as the case list's and the work queue's filters.
 */
export function TimelineFilters({
  categories,
  onChange,
}: TimelineFiltersProps) {
  return (
    <div
      role="group"
      aria-label="Filter by category"
      className="flex flex-wrap gap-2"
    >
      <Button
        size="sm"
        variant={categories.length === 0 ? "default" : "outline"}
        aria-pressed={categories.length === 0}
        onClick={() => {
          onChange([]);
        }}
      >
        All
      </Button>
      {timelineCategories.map((category) => {
        const pressed = categories.includes(category);
        return (
          <Button
            key={category}
            size="sm"
            variant={pressed ? "default" : "outline"}
            aria-pressed={pressed}
            onClick={() => {
              onChange(
                pressed
                  ? categories.filter((other) => other !== category)
                  : [...categories, category],
              );
            }}
          >
            {timelineCategoryLabels[category]}
          </Button>
        );
      })}
    </div>
  );
}
