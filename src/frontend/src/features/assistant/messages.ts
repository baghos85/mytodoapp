import { ApiError, NetworkError } from '../../shared/api/errors';
import type { AssistantLimit } from './types';

/** UI texts of the assistant (SPEC 11.4, 11.9, 11.14). */

export const NOT_AVAILABLE_MESSAGE = 'The assistant is not available for your account.';

/** `detail` of the `409` for a known `clientMessageId` (SPEC 11.4); the other `409` is "still answering". */
export const ALREADY_SENT_DETAIL = 'This message was already sent.';

export const STILL_ANSWERING_MESSAGE = 'The assistant is still answering.';

export const OFFLINE_MESSAGE = "You're offline. You need a connection to use the assistant.";

export const DISCLAIMER =
  'The assistant can make mistakes. Your messages and the tasks it looks up are sent to an AI provider.';

export const TASK_GONE_MESSAGE = 'This task no longer exists.';

/** The stream ended without `done` or `error` (SPEC 11.5): the conversation is loaded again. */
export const CONNECTION_LOST_MESSAGE =
  'The connection was lost. Anything already done stays done. The conversation shows what was saved.';

export const NOT_FINISHED_MESSAGE = 'This answer was not finished.';

export function usedPercentLabel(usedPercent: number): string {
  return `${usedPercent}% of this month's allowance used`;
}

const resetDate = new Intl.DateTimeFormat('en-GB', {
  day: 'numeric',
  month: 'long',
  year: 'numeric',
  timeZone: 'UTC',
});

/** SPEC 11.9, e.g. "... It resets on 1 January 2027 (UTC)." */
export function limitMessage(limit: AssistantLimit, resetsAt: string | null): string {
  const reset = resetsAt ? ` It resets on ${resetDate.format(new Date(resetsAt))} (UTC).` : '';
  return limit === 'user'
    ? `You have used your assistant allowance for this month.${reset}`
    : `The assistant has reached this month's limit for all users.${reset}`;
}

const actionLines: Record<string, { succeeded: string; failed: string }> = {
  create_task: { succeeded: 'Added a task', failed: "Couldn't add the task" },
  update_task: { succeeded: 'Updated a task', failed: "Couldn't update the task" },
  complete_task: { succeeded: 'Completed a task', failed: "Couldn't complete the task" },
};

/**
 * The action line of a write tool (SPEC 11.14: "Added a task", "Couldn't update the task"); `null` for
 * tools that only read, `delete_task` (it shows the card instead) and unknown tools.
 */
export function actionLine(tool: string, succeeded: boolean): string | null {
  const lines = actionLines[tool];
  if (!lines) return null;
  return succeeded ? lines.succeeded : lines.failed;
}

/** A message for the user: an optional heading and the text. */
export interface ChatNotice {
  title?: string;
  detail: string;
}

/**
 * What to show when sending failed before the stream (SPEC 11.4, 11.14): the API's `detail` for `403`,
 * `409`, `429` (rate limit, user and app limit) and `400`; connection problems in our own words.
 */
export function sendErrorNotice(error: unknown): ChatNotice {
  if (error instanceof NetworkError) {
    return {
      detail:
        error.kind === 'timeout'
          ? 'The server took too long to respond. Please try again.'
          : "Couldn't reach the server. Check your connection and try again.",
    };
  }
  if (error instanceof ApiError) {
    if (error.status === 400) {
      return { detail: error.errors?.message?.[0] ?? error.detail ?? 'Please check your message.' };
    }
    if (error.status === 403) return { detail: error.detail ?? NOT_AVAILABLE_MESSAGE };
    if (error.status === 409) return { detail: error.detail ?? STILL_ANSWERING_MESSAGE };
    if (error.status === 429) {
      return { detail: error.detail ?? 'Too many requests. Try again later.' };
    }
  }
  return { detail: 'Something went wrong. Please try again.' };
}
