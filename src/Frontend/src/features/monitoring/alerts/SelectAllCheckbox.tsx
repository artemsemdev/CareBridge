import type { AlertResponse } from "@/shared/api/generated/monitoring";

interface SelectAllCheckboxProps {
  alerts: readonly AlertResponse[];
  selected: ReadonlySet<string>;
  onSelectedChange: (selected: ReadonlySet<string>) => void;
}

/**
 * Selects every alert on screen, or none: checked when all are selected, mixed (`indeterminate`, read as "mixed" by
 * screen readers) when some are.
 */
export function SelectAllCheckbox({
  alerts,
  selected,
  onSelectedChange,
}: SelectAllCheckboxProps) {
  const count = alerts.filter((alert) => selected.has(alert.id)).length;
  const all = alerts.length > 0 && count === alerts.length;
  return (
    <input
      type="checkbox"
      className="size-4 cursor-pointer accent-primary"
      aria-label="Select all alerts on screen"
      checked={all}
      disabled={alerts.length === 0}
      ref={(element) => {
        if (element !== null) {
          element.indeterminate = count > 0 && !all;
        }
      }}
      onChange={() => {
        onSelectedChange(
          all ? new Set() : new Set(alerts.map((alert) => alert.id)),
        );
      }}
    />
  );
}
