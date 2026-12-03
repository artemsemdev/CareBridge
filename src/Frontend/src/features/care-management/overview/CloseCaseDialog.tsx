import { useId, useRef, useState } from "react";
import type { SyntheticEvent } from "react";
import {
  caseOutcomeLabels,
  caseOutcomes,
  isClosingOutcome,
} from "@/features/care-management/components/case-outcomes";
import type { ClosingOutcome } from "@/features/care-management/components/case-outcomes";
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
import { Label } from "@/shared/ui/label";
import { NativeSelect, NativeSelectOption } from "@/shared/ui/native-select";

interface CloseCaseDialogProps {
  /** The case's patient reference, which the dialog names. */
  patientRef: string;
  /** Closing cancels the case's care plan (a draft or active one); the dialog says so. */
  cancelsPlan: boolean;
  open: boolean;
  onOpenChange: (open: boolean) => void;
  /** Closes the case with the chosen outcome. The dialog closes once it settles. */
  onClose: (outcome: ClosingOutcome) => Promise<void>;
}

/**
 * Asks how the case ended before closing it: the API requires an outcome (`CaseOutcome`). Closing is final, and it
 * cancels the care plan, which the dialog says before the user confirms. Without an outcome the form is refused here,
 * with the message linked to the field and the focus moved back to it.
 */
export function CloseCaseDialog({
  patientRef,
  cancelsPlan,
  open,
  onOpenChange,
  onClose,
}: CloseCaseDialogProps) {
  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Close case</DialogTitle>
          <DialogDescription>
            {patientRef}. A closed case cannot be reopened
            {cancelsPlan ? ", and its care plan is canceled." : "."}
          </DialogDescription>
        </DialogHeader>
        <CloseForm onClose={onClose} />
      </DialogContent>
    </Dialog>
  );
}

function CloseForm({ onClose }: Pick<CloseCaseDialogProps, "onClose">) {
  const id = useId();
  const field = useRef<HTMLSelectElement>(null);
  const [outcome, setOutcome] = useState("");
  const [error, setError] = useState<string | undefined>(undefined);
  const [submitting, setSubmitting] = useState(false);

  async function submit(event: SyntheticEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!isClosingOutcome(outcome)) {
      setError("Choose how the case ended.");
      field.current?.focus();
      return;
    }
    setSubmitting(true);
    try {
      await onClose(outcome);
    } finally {
      setSubmitting(false);
    }
  }

  return (
    <form
      noValidate
      aria-label="Close case"
      className="flex flex-col gap-4"
      onSubmit={(event) => {
        void submit(event);
      }}
    >
      <div className="flex flex-col gap-1.5">
        <Label htmlFor={id}>Outcome</Label>
        <NativeSelect
          ref={field}
          id={id}
          className="w-full"
          value={outcome}
          aria-invalid={error !== undefined || undefined}
          aria-describedby={error === undefined ? undefined : `${id}-error`}
          onChange={(event) => {
            setOutcome(event.target.value);
            setError(undefined);
          }}
        >
          <NativeSelectOption value="">Choose an outcome</NativeSelectOption>
          {caseOutcomes.map((value) => (
            <NativeSelectOption key={value} value={value}>
              {caseOutcomeLabels[value]}
            </NativeSelectOption>
          ))}
        </NativeSelect>
        {error !== undefined && (
          <p
            id={`${id}-error`}
            className="text-sm font-medium text-destructive"
          >
            {error}
          </p>
        )}
      </div>
      <DialogFooter>
        <DialogClose asChild>
          <Button type="button" variant="outline">
            Cancel
          </Button>
        </DialogClose>
        <Button type="submit" disabled={submitting}>
          {submitting ? "Closing…" : "Close case"}
        </Button>
      </DialogFooter>
    </form>
  );
}
