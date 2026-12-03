import { XIcon } from "lucide-react";
import { useId } from "react";
import {
  alertSeverities,
  alertStatuses,
  alertStatusLabels,
  alertTypeLabels,
  alertTypes,
  formatSeverities,
  formatStatuses,
  formatTypes,
  hasAlertFilters,
  noAlertFilters,
  parseSeverities,
  parseStatuses,
  parseTypes,
} from "@/features/monitoring/alerts/alert-queue-search";
import type { AlertQueueSearch } from "@/features/monitoring/alerts/alert-queue-search";
import { severityLabels } from "@/features/monitoring/components/grading";
import { Button } from "@/shared/ui/button";
import { Label } from "@/shared/ui/label";
import { NativeSelect, NativeSelectOption } from "@/shared/ui/native-select";

interface AlertFiltersProps {
  search: AlertQueueSearch;
  /** Changes some search params; the page merges them into the address's current ones. */
  onSearchChange: (change: Partial<AlertQueueSearch>) => void;
}

interface ToggleGroupProps<Value extends string> {
  label: string;
  values: readonly Value[];
  labels: Record<Value, string>;
  chosen: readonly Value[];
  /** The "every value" button, pressed when nothing is chosen; none for a filter that always has a value. */
  allLabel?: string;
  onChange: (chosen: Value[]) => void;
}

/** Toggle buttons in a labelled group (`aria-pressed`), like the case list's status filter. */
function ToggleGroup<Value extends string>({
  label,
  values,
  labels,
  chosen,
  allLabel,
  onChange,
}: ToggleGroupProps<Value>) {
  return (
    <div role="group" aria-label={label} className="flex flex-wrap gap-2">
      {allLabel !== undefined && (
        <Button
          size="sm"
          variant={chosen.length === 0 ? "default" : "outline"}
          aria-pressed={chosen.length === 0}
          onClick={() => {
            onChange([]);
          }}
        >
          {allLabel}
        </Button>
      )}
      {values.map((value) => {
        const pressed = chosen.includes(value);
        return (
          <Button
            key={value}
            size="sm"
            variant={pressed ? "default" : "outline"}
            aria-pressed={pressed}
            onClick={() => {
              onChange(
                pressed
                  ? chosen.filter((other) => other !== value)
                  : [...chosen, value],
              );
            }}
          >
            {labels[value]}
          </Button>
        );
      })}
    </div>
  );
}

const escalationOptions = {
  any: "Any",
  true: "Escalated",
  false: "Not escalated",
};

/**
 * The queue's filters: status (open and acknowledged by default), severity, type, escalation and the case. They show
 * the address's search params and change them through `onSearchChange`: the address is the only state.
 */
export function AlertFilters({ search, onSearchChange }: AlertFiltersProps) {
  const escalatedId = useId();
  return (
    <section aria-label="Filters" className="flex flex-col gap-3">
      <ToggleGroup
        label="Filter by status"
        values={alertStatuses}
        labels={alertStatusLabels}
        chosen={parseStatuses(search.status)}
        onChange={(statuses) => {
          onSearchChange({ status: formatStatuses(statuses) });
        }}
      />
      <ToggleGroup
        label="Filter by severity"
        values={alertSeverities}
        labels={severityLabels}
        chosen={parseSeverities(search.severity)}
        allLabel="All severities"
        onChange={(severities) => {
          onSearchChange({ severity: formatSeverities(severities) });
        }}
      />
      <ToggleGroup
        label="Filter by type"
        values={alertTypes}
        labels={alertTypeLabels}
        chosen={parseTypes(search.type)}
        allLabel="All types"
        onChange={(types) => {
          onSearchChange({ type: formatTypes(types) });
        }}
      />
      <div className="flex flex-wrap items-end gap-4">
        <div className="flex flex-col gap-1.5">
          <Label htmlFor={escalatedId}>Escalation</Label>
          <NativeSelect
            id={escalatedId}
            value={String(search.escalated ?? "any")}
            onChange={(event) => {
              const value = event.target.value;
              onSearchChange({
                escalated: value === "any" ? undefined : value === "true",
              });
            }}
          >
            {Object.entries(escalationOptions).map(([value, label]) => (
              <NativeSelectOption key={value} value={value}>
                {label}
              </NativeSelectOption>
            ))}
          </NativeSelect>
        </div>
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
        {hasAlertFilters(search) && (
          <Button
            variant="ghost"
            size="sm"
            onClick={() => {
              onSearchChange(noAlertFilters);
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
