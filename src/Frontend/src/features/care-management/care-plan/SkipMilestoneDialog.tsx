import { useId, useRef, useState } from "react";
import type { SyntheticEvent } from "react";
import type { MilestoneResponse } from "@/shared/api/generated/care-management";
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

/** The API's limit for a skip reason (`Reason`, src/Contexts/CareManagement/README.md). */
const maxSkipReasonLength = 500;

interface SkipMilestoneDialogProps {
  /** The milestone to skip; it stays set while the dialog closes, so the closing dialog keeps its text. */
  milestone: MilestoneResponse | undefined;
  open: boolean;
  onOpenChange: (open: boolean) => void;
  /** Skips the milestone with the reason, trimmed and never empty. The dialog closes once it settles. */
  onSkip: (reason: string) => Promise<void>;
}

/**
 * Asks why a milestone does not apply before skipping it: the API requires a reason (1 to 500 characters). An empty
 * reason is refused here, with the message linked to the field and the focus moved back to it.
 */
export function SkipMilestoneDialog({
  milestone,
  open,
  onOpenChange,
  onSkip,
}: SkipMilestoneDialogProps) {
  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Skip milestone</DialogTitle>
          <DialogDescription>{milestone?.title}</DialogDescription>
        </DialogHeader>
        <SkipForm onSkip={onSkip} />
      </DialogContent>
    </Dialog>
  );
}

function SkipForm({ onSkip }: Pick<SkipMilestoneDialogProps, "onSkip">) {
  const id = useId();
  const field = useRef<HTMLTextAreaElement>(null);
  const [reason, setReason] = useState("");
  const [error, setError] = useState<string | undefined>(undefined);
  const [submitting, setSubmitting] = useState(false);

  async function submit(event: SyntheticEvent<HTMLFormElement>) {
    event.preventDefault();
    const trimmed = reason.trim();
    if (trimmed === "") {
      setError("Enter why this milestone does not apply to the patient.");
      field.current?.focus();
      return;
    }
    setSubmitting(true);
    try {
      await onSkip(trimmed);
    } finally {
      setSubmitting(false);
    }
  }

  return (
    <form
      noValidate
      aria-label="Skip milestone"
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
          maxLength={maxSkipReasonLength}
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
          Why it does not apply to this patient, up to {maxSkipReasonLength}{" "}
          characters.
        </p>
      </div>
      <DialogFooter>
        <DialogClose asChild>
          <Button type="button" variant="outline">
            Cancel
          </Button>
        </DialogClose>
        <Button type="submit" disabled={submitting}>
          {submitting ? "Skipping…" : "Skip milestone"}
        </Button>
      </DialogFooter>
    </form>
  );
}
