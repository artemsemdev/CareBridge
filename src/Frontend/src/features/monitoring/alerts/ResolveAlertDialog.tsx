import { zodResolver } from "@hookform/resolvers/zod";
import { useId } from "react";
import { useForm } from "react-hook-form";
import {
  maxResolutionNoteLength,
  resolveAlertSchema,
} from "@/features/monitoring/alerts/resolve-alert-schema";
import type {
  ResolveAlertFormOutput,
  ResolveAlertFormValues,
} from "@/features/monitoring/alerts/resolve-alert-schema";
import type { AlertResponse } from "@/shared/api/generated/monitoring";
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

interface ResolveAlertDialogProps {
  /** The alert to resolve; it stays set while the dialog closes, so the closing dialog keeps its text. */
  alert: AlertResponse | undefined;
  open: boolean;
  onOpenChange: (open: boolean) => void;
  /** Resolves the alert with the note, trimmed (1 to 1000 characters). The page closes the dialog once it settles. */
  onResolve: (note: string) => Promise<void>;
  /** Where the focus goes when the dialog closes; without it, back to what opened it. */
  onCloseAutoFocus?: (event: Event) => void;
}

/**
 * Asks what was done before resolving an alert: the API requires a note of 1 to 1000 characters (trimmed). React Hook
 * Form with the Zod schema of `resolve-alert-schema.ts`: checked on submit, then as the note changes; the message is the
 * note's accessible description and a failed submit moves the focus back to it. An Open alert may be resolved directly
 * ("dismissed", monitoring README); it then has no acknowledgement.
 */
export function ResolveAlertDialog({
  alert,
  open,
  onOpenChange,
  onResolve,
  onCloseAutoFocus,
}: ResolveAlertDialogProps) {
  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent onCloseAutoFocus={onCloseAutoFocus}>
        <DialogHeader>
          <DialogTitle>Resolve alert</DialogTitle>
          <DialogDescription>{alert?.title}</DialogDescription>
        </DialogHeader>
        <ResolveForm onResolve={onResolve} />
      </DialogContent>
    </Dialog>
  );
}

function ResolveForm({
  onResolve,
}: Pick<ResolveAlertDialogProps, "onResolve">) {
  const id = useId();
  const form = useForm<ResolveAlertFormValues, unknown, ResolveAlertFormOutput>(
    {
      resolver: zodResolver(resolveAlertSchema),
      defaultValues: { note: "" },
    },
  );
  const error = form.formState.errors.note?.message;
  const submit = form.handleSubmit(async ({ note }) => {
    await onResolve(note);
  });

  return (
    <form
      noValidate
      aria-label="Resolve alert"
      className="flex flex-col gap-4"
      onSubmit={(event) => {
        void submit(event);
      }}
    >
      <div className="flex flex-col gap-1.5">
        <Label htmlFor={id}>Resolution note</Label>
        <Textarea
          id={id}
          rows={4}
          aria-invalid={error !== undefined || undefined}
          aria-describedby={
            error === undefined ? `${id}-hint` : `${id}-error ${id}-hint`
          }
          {...form.register("note")}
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
          What was done about the alert, for the record: up to{" "}
          {maxResolutionNoteLength} characters.
        </p>
      </div>
      <DialogFooter>
        <DialogClose asChild>
          <Button type="button" variant="outline">
            Cancel
          </Button>
        </DialogClose>
        <Button type="submit" disabled={form.formState.isSubmitting}>
          {form.formState.isSubmitting ? "Resolving…" : "Resolve alert"}
        </Button>
      </DialogFooter>
    </form>
  );
}
