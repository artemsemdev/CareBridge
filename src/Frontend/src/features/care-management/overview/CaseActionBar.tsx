import { ArchiveIcon, HospitalIcon, PauseIcon, PlayIcon } from "lucide-react";
import type { LucideIcon } from "lucide-react";
import { useId, useState } from "react";
import type {
  CaseAction,
  CaseTransition,
} from "@/features/care-management/api/case-transitions";
import { caseStatusLabels } from "@/features/care-management/cases/case-list-search";
import {
  caseActionLabels,
  caseActionRunningLabels,
  caseActionsByStatus,
  endingCancelsPlan,
} from "@/features/care-management/overview/case-actions";
import { CaseChangeNotice } from "@/features/care-management/overview/CaseChangeNotice";
import { CloseCaseDialog } from "@/features/care-management/overview/CloseCaseDialog";
import { MarkReadmittedDialog } from "@/features/care-management/overview/MarkReadmittedDialog";
import { PutOnHoldDialog } from "@/features/care-management/overview/PutOnHoldDialog";
import type { CaseTransitionNotice } from "@/features/care-management/overview/use-case-transition";
import type { CaseResponse } from "@/shared/api/generated/care-management";
import { Button } from "@/shared/ui/button";

/** The changes that ask for something first: a reason, an outcome or a confirmation. */
type DialogAction = Exclude<CaseAction, "resume">;

const actionIcons: Record<CaseAction, LucideIcon> = {
  putOnHold: PauseIcon,
  resume: PlayIcon,
  close: ArchiveIcon,
  markReadmitted: HospitalIcon,
};

interface CaseActionBarProps {
  caseItem: CaseResponse;
  /** The change being made, if any: its button says so, and every button waits. */
  running?: CaseAction | undefined;
  /** Why the last change was not made, if it was not. */
  notice?: CaseTransitionNotice | undefined;
  onDismissNotice: () => void;
  /** Makes a change. It never rejects: a failure comes back as `notice`. */
  onTransition: (transition: CaseTransition) => Promise<void>;
}

/**
 * The status changes of a case, on its Overview: one button per change its status allows (`caseActionsByStatus`, the
 * case state machine). Resume is one click; putting on hold asks for a reason, closing for an outcome, and readmission
 * for a confirmation, each in its own dialog, which closes once the change settles. A terminal case says it no longer
 * changes. The bar only shows and asks: `CaseStatusActions` sends the changes.
 */
export function CaseActionBar({
  caseItem,
  running,
  notice,
  onDismissNotice,
  onTransition,
}: CaseActionBarProps) {
  const titleId = useId();
  // The open dialog keeps what it said when it opened, so its text does not change while it closes over the new case.
  const [dialog, setDialog] = useState<{
    action: DialogAction;
    open: boolean;
    cancelsPlan: boolean;
  }>();
  const actions = caseActionsByStatus[caseItem.status];
  const cancelsPlan = dialog?.cancelsPlan ?? false;

  function closeDialog() {
    setDialog((current) => current && { ...current, open: false });
  }

  function dialogProps(action: DialogAction) {
    return {
      patientRef: caseItem.patientRef,
      open: dialog?.action === action && dialog.open,
      onOpenChange: (open: boolean) => {
        if (!open) {
          closeDialog();
        }
      },
    };
  }

  async function run(transition: CaseTransition) {
    await onTransition(transition);
    closeDialog();
  }

  return (
    <section aria-labelledby={titleId} className="flex flex-col gap-3">
      <h2 id={titleId} className="sr-only">
        Case status actions
      </h2>
      {notice !== undefined && (
        <CaseChangeNotice notice={notice} onDismiss={onDismissNotice} />
      )}
      {actions.length === 0 ? (
        <p className="text-sm text-muted-foreground">
          This case is {caseStatusLabels[caseItem.status].toLowerCase()}, so its
          status no longer changes.
        </p>
      ) : (
        <div className="flex flex-wrap gap-2">
          {actions.map((action) => {
            const Icon = actionIcons[action];
            return (
              <Button
                key={action}
                variant="outline"
                disabled={running !== undefined}
                onClick={() => {
                  if (action === "resume") {
                    void onTransition({ action });
                  } else {
                    setDialog({
                      action,
                      open: true,
                      cancelsPlan: endingCancelsPlan(caseItem.carePlan),
                    });
                  }
                }}
              >
                <Icon aria-hidden="true" />
                {running === action
                  ? caseActionRunningLabels[action]
                  : caseActionLabels[action]}
              </Button>
            );
          })}
        </div>
      )}
      <PutOnHoldDialog
        {...dialogProps("putOnHold")}
        onPutOnHold={(reason) => run({ action: "putOnHold", reason })}
      />
      <CloseCaseDialog
        {...dialogProps("close")}
        cancelsPlan={cancelsPlan}
        onClose={(outcome) => run({ action: "close", outcome })}
      />
      <MarkReadmittedDialog
        {...dialogProps("markReadmitted")}
        cancelsPlan={cancelsPlan}
        onConfirm={() => run({ action: "markReadmitted" })}
      />
    </section>
  );
}
