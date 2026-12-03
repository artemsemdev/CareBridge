import { CaseActionBar } from "@/features/care-management/overview/CaseActionBar";
import { useCaseTransition } from "@/features/care-management/overview/use-case-transition";
import type { CaseResponse } from "@/shared/api/generated/care-management";

interface CaseStatusActionsProps {
  caseItem: CaseResponse;
  /** The case's ETag as read, sent back in `If-Match`. */
  etag: string | null;
}

/**
 * The status changes of a case for a user who may make them (`cases.write`): `CaseActionBar` asks, and
 * `useCaseTransition` sends the change over the case's ETag and keeps the notice of a failed one.
 */
export function CaseStatusActions({ caseItem, etag }: CaseStatusActionsProps) {
  const { notice, dismissNotice, running, transition } = useCaseTransition(
    caseItem.id,
    etag,
  );
  return (
    <CaseActionBar
      caseItem={caseItem}
      running={running}
      notice={notice}
      onDismissNotice={dismissNotice}
      onTransition={transition}
    />
  );
}
