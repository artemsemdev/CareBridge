import { FilterIcon, XIcon } from "lucide-react";
import { useId, useState } from "react";
import type { SubmitEvent } from "react";
import {
  auditEventTypesBySource,
  auditSourceLabels,
  eventTypeName,
} from "@/features/audit/explorer/audit-event-types";
import type { AuditSource } from "@/features/audit/explorer/audit-event-types";
import {
  hasAuditFilters,
  noAuditFilters,
  uuidPattern,
} from "@/features/audit/explorer/audit-search";
import type { AuditSearch } from "@/features/audit/explorer/audit-search";
import { Button } from "@/shared/ui/button";
import { Input } from "@/shared/ui/input";
import { Label } from "@/shared/ui/label";
import {
  NativeSelect,
  NativeSelectOptGroup,
  NativeSelectOption,
} from "@/shared/ui/native-select";

interface AuditFiltersProps {
  /** The filters in the address. The page remounts the form (`key`) when they change, so it shows them. */
  search: AuditSearch;
  /** Puts the filters in the address; the page starts the list again from its first page. */
  onApply: (change: Partial<AuditSearch>) => void;
}

type IdField = "caseId" | "actorId";

const idLabels: Record<IdField, string> = {
  caseId: "Case ID",
  actorId: "Actor (user ID)",
};

/**
 * The explorer's filters (#88), the ones the API offers: a case, the user who acted, an event type and a range of UTC
 * days. They apply together with "Apply filters", so typing an id does not reload the list on every key; an id that is
 * not a UUID is reported on its field and nothing changes.
 */
export function AuditFilters({ search, onApply }: AuditFiltersProps) {
  const formId = useId();
  const [draft, setDraft] = useState({
    caseId: search.caseId ?? "",
    actorId: search.actorId ?? "",
    eventType: search.eventType ?? "",
    from: search.from ?? "",
    to: search.to ?? "",
  });
  const [invalid, setInvalid] = useState<readonly IdField[]>([]);

  function submit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault();
    const wrong = (["caseId", "actorId"] as const).filter(
      (field) =>
        draft[field].trim() !== "" && !uuidPattern.test(draft[field].trim()),
    );
    setInvalid(wrong);
    if (wrong.length > 0) {
      return;
    }
    const value = (text: string) =>
      text.trim() === "" ? undefined : text.trim().toLowerCase();
    onApply({
      caseId: value(draft.caseId),
      actorId: value(draft.actorId),
      eventType: draft.eventType === "" ? undefined : draft.eventType,
      from: draft.from === "" ? undefined : draft.from,
      to: draft.to === "" ? undefined : draft.to,
    });
  }

  return (
    <form
      role="search"
      aria-label="Filter the audit log"
      className="flex flex-col gap-3"
      onSubmit={submit}
      noValidate
    >
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
        {(["caseId", "actorId"] as const).map((field) => (
          <div key={field} className="flex flex-col gap-1.5">
            <Label htmlFor={`${formId}-${field}`}>{idLabels[field]}</Label>
            <Input
              id={`${formId}-${field}`}
              value={draft[field]}
              placeholder="019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d"
              spellCheck={false}
              autoComplete="off"
              className="font-mono text-xs"
              aria-invalid={invalid.includes(field) ? true : undefined}
              aria-describedby={
                invalid.includes(field) ? `${formId}-${field}-error` : undefined
              }
              onChange={(event) => {
                setDraft({ ...draft, [field]: event.target.value });
              }}
            />
            {invalid.includes(field) && (
              <p
                id={`${formId}-${field}-error`}
                className="text-xs text-destructive"
              >
                Enter a whole ID: 32 hexadecimal digits in five groups.
              </p>
            )}
          </div>
        ))}
        <div className="flex flex-col gap-1.5">
          <Label htmlFor={`${formId}-eventType`}>Event type</Label>
          <NativeSelect
            id={`${formId}-eventType`}
            className="w-full"
            value={draft.eventType}
            onChange={(event) => {
              setDraft({ ...draft, eventType: event.target.value });
            }}
          >
            <NativeSelectOption value="">Every event type</NativeSelectOption>
            {(Object.keys(auditEventTypesBySource) as AuditSource[]).map(
              (source) => (
                <NativeSelectOptGroup
                  key={source}
                  label={auditSourceLabels[source]}
                >
                  {auditEventTypesBySource[source].map((event) => (
                    <NativeSelectOption
                      key={event}
                      value={eventTypeName(source, event)}
                    >
                      {event}
                    </NativeSelectOption>
                  ))}
                </NativeSelectOptGroup>
              ),
            )}
          </NativeSelect>
        </div>
        {(["from", "to"] as const).map((field) => (
          <div key={field} className="flex flex-col gap-1.5">
            <Label htmlFor={`${formId}-${field}`}>
              {field === "from" ? "Occurred from (UTC)" : "Occurred to (UTC)"}
            </Label>
            <Input
              id={`${formId}-${field}`}
              type="date"
              value={draft[field]}
              min={field === "to" && draft.from !== "" ? draft.from : undefined}
              max={field === "from" && draft.to !== "" ? draft.to : undefined}
              onChange={(event) => {
                setDraft({ ...draft, [field]: event.target.value });
              }}
            />
          </div>
        ))}
      </div>
      <div className="flex flex-wrap gap-2">
        <Button type="submit">
          <FilterIcon aria-hidden="true" />
          Apply filters
        </Button>
        {hasAuditFilters(search) && (
          <Button
            type="button"
            variant="ghost"
            onClick={() => {
              onApply(noAuditFilters);
            }}
          >
            <XIcon aria-hidden="true" />
            Clear filters
          </Button>
        )}
      </div>
    </form>
  );
}
