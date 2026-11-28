import { ApiError, NetworkError } from '../../shared/api/errors';
import type { TaskPriority } from './types';

/** Explains disabled task controls while offline (SPEC 6.5). */
export const OFFLINE_TASKS_MESSAGE = "You're offline. You need a connection to change tasks.";

export const PRIORITY_LABELS: Record<TaskPriority, string> = {
  low: 'Low',
  medium: 'Medium',
  high: 'High',
};

/** A failed task request that is not about one field. */
export function taskErrorMessage(error: unknown): string {
  if (error instanceof NetworkError) {
    return error.kind === 'timeout'
      ? 'The server took too long to respond. Please try again.'
      : "Couldn't reach the server. Check your connection and try again.";
  }
  // 404 detail text is not part of the contract the UI relies on: the task or its target list is gone.
  if (error instanceof ApiError && error.status === 404) {
    return 'This task or its list no longer exists. Close the dialog to see the current tasks.';
  }
  return 'Something went wrong. Please try again.';
}
