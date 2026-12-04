import { Button } from "@/shared/ui/button";

interface ToggleGroupProps<Value extends string> {
  label: string;
  values: readonly Value[];
  labels: Record<Value, string>;
  chosen: readonly Value[];
  /** The "every value" button, pressed when nothing is chosen; none for a filter that always has a value. */
  allLabel?: string;
  onChange: (chosen: Value[]) => void;
}

/** Toggle buttons in a labelled group (`aria-pressed`), like the case list's and the alert queue's filters. */
export function ToggleGroup<Value extends string>({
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
