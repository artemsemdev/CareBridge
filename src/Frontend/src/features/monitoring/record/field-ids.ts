export interface FieldIds {
  id: string;
  hintId: string;
  errorId: string;
  describedBy: string;
}

/** The ids of a field, its hint and its error, and its `aria-describedby`: the error first, once there is one. */
export function fieldIds(
  formId: string,
  field: string,
  error: string | undefined,
): FieldIds {
  const id = `${formId}-${field}`;
  const hintId = `${id}-hint`;
  const errorId = `${id}-error`;
  return {
    id,
    hintId,
    errorId,
    describedBy: error === undefined ? hintId : `${errorId} ${hintId}`,
  };
}
