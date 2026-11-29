import { useCallback, useSyncExternalStore } from 'react';
import { todayIn, type DateOnly } from '../lib/dates';

/** How often an open page checks whether local midnight has passed. */
export const TODAY_CHECK_INTERVAL_MS = 60_000;

function subscribe(onChange: () => void): () => void {
  const timer = setInterval(onChange, TODAY_CHECK_INTERVAL_MS);
  // Coming back to the app (e.g. the next morning) updates the date at once.
  window.addEventListener('focus', onChange);
  document.addEventListener('visibilitychange', onChange);
  return () => {
    clearInterval(timer);
    window.removeEventListener('focus', onChange);
    document.removeEventListener('visibilitychange', onChange);
  };
}

/**
 * Today's date (`YYYY-MM-DD`) in `timeZone`, updated after local midnight (SPEC 5.1, 6.4). Used in the
 * Today/Upcoming query keys, so those views refetch when the date changes.
 */
export function useToday(timeZone: string): DateOnly {
  const getSnapshot = useCallback(() => todayIn(timeZone), [timeZone]);
  return useSyncExternalStore(subscribe, getSnapshot);
}
