import * as z from "zod/mini";

/** `CareTask.MaxAssigneeLength`: a subject is 1 to 256 characters, without white space (coordination README). */
export const maxAssigneeLength = 256;

export const assignTaskMessages = {
  required: "Enter the user ID of the person who gets the task.",
  whitespace: "A user ID has no spaces.",
  tooLong: `A user ID is at most ${String(maxAssigneeLength)} characters.`,
} as const;

/**
 * The "Assign to someone else" form (`POST /v1/tasks/{id}:assign`, `AssignTaskRequest`): the assignee's subject as
 * the identity provider issues it (the same value a task's `assigneeId` shows), trimmed, 1 to 256 characters without
 * white space, as the domain's `ValidateAssignee` checks it. The API checks again (`400` on `assigneeId`).
 */
export const assignTaskSchema = z.object({
  assigneeId: z
    .string()
    .check(
      z.trim(),
      z.minLength(1, assignTaskMessages.required),
      z.maxLength(maxAssigneeLength, assignTaskMessages.tooLong),
      z.regex(/^\S+$/, assignTaskMessages.whitespace),
    ),
});

export type AssignTaskFormValues = z.input<typeof assignTaskSchema>;
export type AssignTaskFormOutput = z.output<typeof assignTaskSchema>;
