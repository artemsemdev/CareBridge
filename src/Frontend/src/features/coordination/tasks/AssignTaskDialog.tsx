import { zodResolver } from "@hookform/resolvers/zod";
import { useId } from "react";
import { useForm } from "react-hook-form";
import { assignTaskSchema } from "@/features/coordination/tasks/assign-task-schema";
import type {
  AssignTaskFormOutput,
  AssignTaskFormValues,
} from "@/features/coordination/tasks/assign-task-schema";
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
import { Input } from "@/shared/ui/input";
import { Label } from "@/shared/ui/label";

interface AssignTaskDialogProps {
  /** The task's title, for the description; it stays set while the dialog closes. */
  title: string | undefined;
  open: boolean;
  onOpenChange: (open: boolean) => void;
  /** The subjects the screen has seen as assignees, offered as suggestions: the API's values, no directory. */
  knownAssignees: readonly string[];
  /** Assigns the task; the page closes the dialog once it settles. */
  onAssign: (assigneeId: string) => Promise<void>;
}

/**
 * Assigns a task to someone else (`coordination.assign`). There is no user directory (coordination README, "API"): the
 * assignee is the person's user ID (their sign-in subject), as the queue shows it, with the assignees the queue has
 * loaded as suggestions. React Hook Form with `assign-task-schema.ts`; the message is the field's description.
 */
export function AssignTaskDialog({
  title,
  open,
  onOpenChange,
  knownAssignees,
  onAssign,
}: AssignTaskDialogProps) {
  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Assign task</DialogTitle>
          <DialogDescription>{title}</DialogDescription>
        </DialogHeader>
        <AssignForm knownAssignees={knownAssignees} onAssign={onAssign} />
      </DialogContent>
    </Dialog>
  );
}

function AssignForm({
  knownAssignees,
  onAssign,
}: Pick<AssignTaskDialogProps, "knownAssignees" | "onAssign">) {
  const id = useId();
  const form = useForm<AssignTaskFormValues, unknown, AssignTaskFormOutput>({
    resolver: zodResolver(assignTaskSchema),
    defaultValues: { assigneeId: "" },
  });
  const error = form.formState.errors.assigneeId?.message;
  const submit = form.handleSubmit(async ({ assigneeId }) => {
    await onAssign(assigneeId);
  });

  return (
    <form
      noValidate
      aria-label="Assign task"
      className="flex flex-col gap-4"
      onSubmit={(event) => {
        void submit(event);
      }}
    >
      <div className="flex flex-col gap-1.5">
        <Label htmlFor={id}>User ID</Label>
        <Input
          id={id}
          autoComplete="off"
          list={`${id}-known`}
          aria-invalid={error !== undefined || undefined}
          aria-describedby={
            error === undefined ? `${id}-hint` : `${id}-error ${id}-hint`
          }
          {...form.register("assigneeId")}
        />
        <datalist id={`${id}-known`}>
          {knownAssignees.map((subject) => (
            <option key={subject} value={subject} />
          ))}
        </datalist>
        {error !== undefined && (
          <p
            id={`${id}-error`}
            className="text-sm font-medium text-destructive"
          >
            {error}
          </p>
        )}
        <p id={`${id}-hint`} className="text-sm text-muted-foreground">
          The person&apos;s sign-in user ID, as the task list shows assignees.
          There is no staff directory yet.
        </p>
      </div>
      <DialogFooter>
        <DialogClose asChild>
          <Button type="button" variant="outline">
            Cancel
          </Button>
        </DialogClose>
        <Button type="submit" disabled={form.formState.isSubmitting}>
          {form.formState.isSubmitting ? "Assigning…" : "Assign task"}
        </Button>
      </DialogFooter>
    </form>
  );
}
