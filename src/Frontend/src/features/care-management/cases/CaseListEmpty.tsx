import { FolderHeartIcon, SearchXIcon } from "lucide-react";
import { EmptyState } from "@/shared/states/EmptyState";
import { Button } from "@/shared/ui/button";

interface CaseListEmptyProps {
  /** Filters are set: they match nothing, rather than there being no case at all. */
  filtered: boolean;
  /** The user may open cases (`cases.write`): the empty caseload points to New case. */
  canOpenCases: boolean;
  onClearFilters: () => void;
}

/** The caseload with no cases, in place of the table: the filters match nothing, or no case is open yet. */
export function CaseListEmpty({
  filtered,
  canOpenCases,
  onClearFilters,
}: CaseListEmptyProps) {
  if (filtered) {
    return (
      <EmptyState
        icon={SearchXIcon}
        title="No cases match these filters"
        description="Change or clear the filters to see more cases."
        action={
          <Button variant="outline" onClick={onClearFilters}>
            Clear filters
          </Button>
        }
      />
    );
  }
  return (
    <EmptyState
      icon={FolderHeartIcon}
      title="No cases yet"
      description={
        canOpenCases
          ? "Open the first case with New case."
          : "Cases appear here once a care coordinator opens them."
      }
    />
  );
}
