import { SearchIcon, XIcon } from "lucide-react";
import { useEffect, useId, useState } from "react";
import {
  caseStatuses,
  caseStatusLabels,
  formatStatuses,
  hasFilters,
  noCaseFilters,
  parsePatientRefSearch,
  parseStatuses,
} from "@/features/care-management/cases/case-list-search";
import type { CaseListSearch } from "@/features/care-management/cases/case-list-search";
import type { CaseStatus } from "@/shared/api/generated/care-management";
import { Button } from "@/shared/ui/button";
import { Input } from "@/shared/ui/input";
import {
  InputGroup,
  InputGroupAddon,
  InputGroupInput,
} from "@/shared/ui/input-group";
import { Label } from "@/shared/ui/label";

/** How long the patient reference search waits after the last keystroke before it filters the list. */
const patientRefDebounceMs = 300;

export interface SearchChangeOptions {
  /** Replace the current history entry instead of adding one (typing in the search box). */
  replace?: boolean;
}

interface CaseFiltersProps {
  search: CaseListSearch;
  /**
   * Changes some of the search params: the page merges `change` into the address's current params (not into
   * `search`, which may be a render behind), so two quick changes never undo each other.
   */
  onSearchChange: (
    change: Partial<CaseListSearch>,
    options?: SearchChangeOptions,
  ) => void;
}

/**
 * The case list's filters: status (any number of them), discharge date range and patient reference. They show the
 * address's search params and change them through `onSearchChange`; the page navigates, so the address stays the only
 * state. Only the search box keeps what is being typed until it pauses (`patientRefDebounceMs`).
 */
export function CaseFilters({ search, onSearchChange }: CaseFiltersProps) {
  const statuses = parseStatuses(search.status);

  function setStatuses(next: readonly CaseStatus[]) {
    onSearchChange({ status: formatStatuses(next) });
  }

  return (
    <section aria-label="Filters" className="flex flex-col gap-4">
      <div
        role="group"
        aria-label="Filter by status"
        className="flex flex-wrap gap-2"
      >
        <Button
          size="sm"
          variant={statuses.length === 0 ? "default" : "outline"}
          aria-pressed={statuses.length === 0}
          onClick={() => {
            setStatuses([]);
          }}
        >
          All statuses
        </Button>
        {caseStatuses.map((status) => {
          const pressed = statuses.includes(status);
          return (
            <Button
              key={status}
              size="sm"
              variant={pressed ? "default" : "outline"}
              aria-pressed={pressed}
              onClick={() => {
                setStatuses(
                  pressed
                    ? statuses.filter((other) => other !== status)
                    : [...statuses, status],
                );
              }}
            >
              {caseStatusLabels[status]}
            </Button>
          );
        })}
      </div>

      <div className="flex flex-wrap items-start gap-4">
        <PatientRefSearch
          value={search.patientRef}
          onCommit={(patientRef) => {
            onSearchChange({ patientRef }, { replace: true });
          }}
        />
        <DateFilter
          label="Discharged from"
          value={search.dischargedFrom}
          max={search.dischargedTo}
          onChange={(dischargedFrom) => {
            onSearchChange({ dischargedFrom });
          }}
        />
        <DateFilter
          label="Discharged to"
          value={search.dischargedTo}
          min={search.dischargedFrom}
          onChange={(dischargedTo) => {
            onSearchChange({ dischargedTo });
          }}
        />
        {hasFilters(search) && (
          <Button
            variant="ghost"
            size="sm"
            className="self-end"
            onClick={() => {
              onSearchChange(noCaseFilters);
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

interface DateFilterProps {
  label: string;
  value: string | undefined;
  min?: string | undefined;
  max?: string | undefined;
  onChange: (value: string | undefined) => void;
}

function DateFilter({ label, value, min, max, onChange }: DateFilterProps) {
  const id = useId();
  return (
    <div className="flex flex-col gap-1.5">
      <Label htmlFor={id}>{label}</Label>
      <Input
        id={id}
        type="date"
        className="w-40"
        value={value ?? ""}
        min={min}
        max={max}
        onChange={(event) => {
          onChange(event.target.value === "" ? undefined : event.target.value);
        }}
      />
    </div>
  );
}

interface PatientRefSearchProps {
  /** The search in the address. */
  value: string | undefined;
  /** Puts a search in the address, `undefined` to remove it. */
  onCommit: (value: string | undefined) => void;
}

/**
 * The patient reference search box. It filters once typing pauses, and only with a search the API accepts (`PT-` and
 * up to 10 digits); anything else shows a message and leaves the list as it is. When the address changes from
 * elsewhere (the back button, "Clear filters"), the box shows the address's search.
 */
function PatientRefSearch({ value, onCommit }: PatientRefSearchProps) {
  const id = useId();
  const [draft, setDraft] = useState(value ?? "");
  const [seenValue, setSeenValue] = useState(value);
  const parsed = parsePatientRefSearch(draft);

  // The address changed: show its search, unless it is what the box already holds (the box's own commit).
  if (value !== seenValue) {
    setSeenValue(value);
    if (value !== parsed.value) {
      setDraft(value ?? "");
    }
  }

  const pending = parsed.state !== "invalid" && parsed.value !== value;
  const next = parsed.value;
  useEffect(() => {
    if (!pending) {
      return undefined;
    }
    const timer = setTimeout(() => {
      onCommit(next);
    }, patientRefDebounceMs);
    return () => {
      clearTimeout(timer);
    };
  }, [pending, next, onCommit]);

  const invalid = parsed.state === "invalid";
  return (
    <div className="flex flex-col gap-1.5">
      <Label htmlFor={id}>Patient reference</Label>
      <InputGroup className="w-56">
        <InputGroupAddon>
          <SearchIcon aria-hidden="true" />
        </InputGroupAddon>
        <InputGroupInput
          id={id}
          type="search"
          placeholder="PT-0001"
          autoComplete="off"
          spellCheck={false}
          value={draft}
          aria-invalid={invalid || undefined}
          aria-describedby={`${id}-hint`}
          onChange={(event) => {
            setDraft(event.target.value);
          }}
        />
      </InputGroup>
      <p
        id={`${id}-hint`}
        className={
          invalid ? "text-sm text-destructive" : "text-sm text-muted-foreground"
        }
      >
        {invalid
          ? "Search by the start of a reference: PT- and up to 10 digits."
          : "The start of a reference, for example PT-0001."}
      </p>
    </div>
  );
}
