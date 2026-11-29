import { useId } from 'react';

/** Ids for a field's hint and error, plus its full `aria-describedby` (incl. the caller's own). */
export function useFieldDescription(
  hint: string | undefined,
  error: string | undefined,
  describedBy: string | undefined,
) {
  const id = useId();
  const hintId = `${id}-hint`;
  const errorId = `${id}-error`;
  const ids = [hint ? hintId : null, error ? errorId : null, describedBy ?? null];
  return { id, hintId, errorId, describedBy: ids.filter(Boolean).join(' ') || undefined };
}
