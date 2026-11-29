import { ApiError, NetworkError } from '../../shared/api/errors';
import type { TaskPriority } from './types';

/** Explains disabled task controls while offline (SPEC 6.5). */
export const OFFLINE_TASKS_MESSAGE = "You're offline. You need a connection to change tasks.";

export const PRIORITY_LABELS: Record<TaskPriority, string> = {
  low: 'Low',
  medium: 'Medium',
  high: 'High',
};

/** `404` in the task dialog: the task or its (target) list is gone. */
export const TASK_GONE_MESSAGE =
  'This task or its list no longer exists. Close the dialog to see the current tasks.';
/** `404` in quick add (no dialog there, and no task yet): the target list is gone. */
export const QUICK_ADD_LIST_GONE_MESSAGE = "Couldn't add the task. Its list no longer exists.";

/** Where the message is shown: the task dialog, or the inline quick add (SPEC 6.3). */
export type TaskErrorContext = 'dialog' | 'quickAdd';

/** A failed task request that is not about one field. */
export function taskErrorMessage(error: unknown, context: TaskErrorContext = 'dialog'): string {
  const prefix = context === 'quickAdd' ? "Couldn't add the task. " : '';
  if (error instanceof NetworkError) {
    return error.kind === 'timeout'
      ? `${prefix}The server took too long to respond. Please try again.`
      : `${prefix}Couldn't reach the server. Check your connection and try again.`;
  }
  // 404 detail text is not part of the contract the UI relies on: the task or its target list is gone.
  if (error instanceof ApiError && error.status === 404) {
    return context === 'quickAdd' ? QUICK_ADD_LIST_GONE_MESSAGE : TASK_GONE_MESSAGE;
  }
  return `${prefix}Something went wrong. Please try again.`;
}
