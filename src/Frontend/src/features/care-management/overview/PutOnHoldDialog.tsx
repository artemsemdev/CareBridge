import { useId, useRef, useState } from "react";
import type { SyntheticEvent } from "react";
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
import { Textarea } from "@/shared/ui/textarea";

/** The API's limit for a hold reason (`Reason`, src/Contexts/CareManagement/README.md). */
const maxHoldReasonLength = 500;

interface PutOnHoldDialogProps {
  /** The case's patient reference, which the dialog names. */
  patientRef: string;
  open: boolean;
  onOpenChange: (open: boolean) => void;
  /** Puts the case on hold with the reason, trimmed and never empty. The dialog closes once it settles. */
  onPutOnHold: (reason: string) => Promise<void>;
}

/**
 * Asks why follow-up pauses before putting a case on hold: the API requires a reason (1 to 500 characters). An empty
 * reason is refused here, with the message linked to the field and the focus moved back to it.
 */
export function PutOnHoldDialog({
  patientRef,
  open,
  onOpenChange,
  onPutOnHold,
}: PutOnHoldDialogProps) {
  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Put case on hold</DialogTitle>
          <DialogDescription>{patientRef}</DialogDescription>
        </DialogHeader>
        <HoldForm onPutOnHold={onPutOnHold} />
      </DialogContent>
    </Dialog>
  );
}

function HoldForm({ onPutOnHold }: Pick<PutOnHoldDialogProps, "onPutOnHold">) {
  const id = useId();
  const field = useRef<HTMLTextAreaElement>(null);
  const [reason, setReason] = useState("");
  const [error, setError] = useState<string | undefined>(undefined);
  const [submitting, setSubmitting] = useState(false);

  async function submit(event: SyntheticEvent<HTMLFormElement>) {
    event.preventDefault();
    const trimmed = reason.trim();
    if (trimmed === "") {
      setError("Enter why follow-up pauses for this patient.");
      field.current?.focus();
      return;
    }
    setSubmitting(true);
    try {
      await onPutOnHold(trimmed);
    } finally {
      setSubmitting(false);
    }
  }

  return (
    <form
      noValidate
      aria-label="Put case on hold"
      className="flex flex-col gap-4"
      onSubmit={(event) => {
        void submit(event);
      }}
    >
      <div className="flex flex-col gap-1.5">
        <Label htmlFor={id}>Reason</Label>
        <Textarea
          ref={field}
          id={id}
          value={reason}
          maxLength={maxHoldReasonLength}
          aria-invalid={error !== undefined || undefined}
          aria-describedby={
            error === undefined ? `${id}-hint` : `${id}-error ${id}-hint`
          }
          onChange={(event) => {
            setReason(event.target.value);
            setError(undefined);
          }}
        />
        {error !== undefined && (
          <p
            id={`${id}-error`}
            className="text-sm font-medium text-destructive"
          >
            {error}
          </p>
        )}
        <p id={`${id}-hint`} className="text-sm text-muted-foreground">
          Why follow-up pauses, up to {maxHoldReasonLength} characters.
          Milestones keep falling due while the case is on hold.
        </p>
      </div>
      <DialogFooter>
        <DialogClose asChild>
          <Button type="button" variant="outline">
            Cancel
          </Button>
        </DialogClose>
        <Button type="submit" disabled={submitting}>
          {submitting ? "Putting on hold…" : "Put on hold"}
        </Button>
      </DialogFooter>
    </form>
  );
}
