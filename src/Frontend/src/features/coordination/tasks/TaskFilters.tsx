import { XIcon } from "lucide-react";
import { ToggleGroup } from "@/features/coordination/components/ToggleGroup";
import {
  formatTaskPriorities,
  formatTaskStatuses,
  formatTaskTypes,
  hasTaskFilters,
  noTaskFilters,
  parseTaskPriorities,
  parseTaskStatuses,
  parseTaskTypes,
  taskPriorities,
  taskPriorityLabels,
  taskStatuses,
  taskStatusLabels,
  taskTypeLabels,
  taskTypes,
} from "@/features/coordination/tasks/task-queue-search";
import type { TaskQueueSearch } from "@/features/coordination/tasks/task-queue-search";
import { Button } from "@/shared/ui/button";

interface TaskFiltersProps {
  search: TaskQueueSearch;
  /** Changes some search params; the page merges them into the address's current ones. */
  onSearchChange: (change: Partial<TaskQueueSearch>) => void;
}

/**
 * The queue's filters: status (open, in progress and deferred by default; the board shows a column per status
 * chosen), priority, type and the case. They show the address's search params and change them through
 * `onSearchChange`: the address is the only state.
 */
export function TaskFilters({ search, onSearchChange }: TaskFiltersProps) {
  return (
    <section aria-label="Filters" className="flex flex-col gap-3">
      <ToggleGroup
        label="Filter by status"
        values={taskStatuses}
        labels={taskStatusLabels}
        chosen={parseTaskStatuses(search.status)}
        onChange={(statuses) => {
          onSearchChange({ status: formatTaskStatuses(statuses) });
        }}
      />
      <ToggleGroup
        label="Filter by priority"
        values={taskPriorities}
        labels={taskPriorityLabels}
        chosen={parseTaskPriorities(search.priority)}
        allLabel="All priorities"
        onChange={(priorities) => {
          onSearchChange({ priority: formatTaskPriorities(priorities) });
        }}
      />
      <div className="flex flex-wrap items-center gap-4">
        <ToggleGroup
          label="Filter by type"
          values={taskTypes}
          labels={taskTypeLabels}
          chosen={parseTaskTypes(search.type)}
          allLabel="All types"
          onChange={(types) => {
            onSearchChange({ type: formatTaskTypes(types) });
          }}
        />
        {search.caseId !== undefined && (
          <Button
            variant="outline"
            size="sm"
            aria-label="One case only: show every case"
            onClick={() => {
              onSearchChange({ caseId: undefined });
            }}
          >
            One case only
            <XIcon aria-hidden="true" data-icon="inline-end" />
          </Button>
        )}
        {hasTaskFilters(search) && (
          <Button
            variant="ghost"
            size="sm"
            onClick={() => {
              onSearchChange(noTaskFilters);
            }}
          >
            <XIcon aria-hidden="true" />
            Clear filters
          </Button>
        )}
      </div>
    </section>
  );
}
