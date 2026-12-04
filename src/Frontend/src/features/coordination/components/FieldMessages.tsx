import type { FieldIds } from "@/features/coordination/components/field-ids";

/** A field's error, once it has one, and its hint: both its accessible description (`FieldIds.describedBy`). */
export function FieldMessages({
  ids,
  error,
  hint,
}: {
  ids: FieldIds;
  error: string | undefined;
  hint: string;
}) {
  return (
    <>
      {error !== undefined && (
        <p id={ids.errorId} className="text-sm font-medium text-destructive">
          {error}
        </p>
      )}
      <p id={ids.hintId} className="text-sm text-muted-foreground">
        {hint}
      </p>
    </>
  );
}
