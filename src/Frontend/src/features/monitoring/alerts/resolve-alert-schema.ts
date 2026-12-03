import * as z from "zod/mini";
import type { ResolveAlertRequest } from "@/shared/api/generated/monitoring";

/** `ResolutionNote.MaxLength` (monitoring README, "Lifecycle"): a note is 1 to 1000 characters once trimmed. */
export const maxResolutionNoteLength = 1000;

export const resolveAlertMessages = {
  noteRequired: "Enter what was done about the alert.",
  noteTooLong: `A note is at most ${String(maxResolutionNoteLength)} characters.`,
} as const;

/**
 * The resolve form (`POST /v1/alerts/{id}:resolve`, `ResolveAlertRequest`): the note, trimmed, 1 to 1000 characters,
 * as the domain's `ResolutionNote` checks it, with its own wording. The API checks again (`400` on `note`).
 */
export const resolveAlertSchema = z.object({
  note: z
    .string()
    .check(
      z.trim(),
      z.minLength(1, resolveAlertMessages.noteRequired),
      z.maxLength(maxResolutionNoteLength, resolveAlertMessages.noteTooLong),
    ),
});

export type ResolveAlertFormValues = z.input<typeof resolveAlertSchema>;
/** The note as the API takes it: the request's only field. */
export type ResolveAlertFormOutput = z.output<typeof resolveAlertSchema> &
  Record<keyof ResolveAlertRequest, string>;
