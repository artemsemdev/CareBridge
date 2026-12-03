import { useState } from "react";
import { Button } from "@/shared/ui/button";
import {
  Dialog,
  DialogClose,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/shared/ui/dialog";

interface MarkReadmittedDialogProps {
  /** The case's patient reference, which the dialog names. */
  patientRef: string;
  /** Readmission cancels the case's care plan (a draft or active one); the dialog says so. */
  cancelsPlan: boolean;
  open: boolean;
  onOpenChange: (open: boolean) => void;
  /** Marks the patient readmitted. The dialog closes once it settles. */
  onConfirm: () => Promise<void>;
}

/**
 * Confirms a readmission before it is recorded: it ends the case for good (Readmitted is terminal) and cancels the care
 * plan, so it is never one click away.
 */
export function MarkReadmittedDialog({
  patientRef,
  cancelsPlan,
  open,
  onOpenChange,
  onConfirm,
}: MarkReadmittedDialogProps) {
  const [submitting, setSubmitting] = useState(false);

  async function confirm() {
    setSubmitting(true);
    try {
      await onConfirm();
    } finally {
      setSubmitting(false);
    }
  }

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Mark patient readmitted</DialogTitle>
          <DialogDescription>
            {patientRef} was admitted to hospital again. This ends the case for
            good
            {cancelsPlan ? " and cancels its care plan." : "."}
          </DialogDescription>
        </DialogHeader>
        <DialogFooter>
          <DialogClose asChild>
            <Button type="button" variant="outline">
              Cancel
            </Button>
          </DialogClose>
          <Button
            type="button"
            disabled={submitting}
            onClick={() => {
              void confirm();
            }}
          >
            {submitting ? "Marking readmitted…" : "Mark readmitted"}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}
