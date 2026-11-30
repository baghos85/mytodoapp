import { ApiError, NetworkError } from '../../shared/api/errors';

/** Explains disabled list controls while offline (SPEC 6.5). */
export const OFFLINE_LISTS_MESSAGE = "You're offline. You need a connection to change lists.";

export const LISTS_LOAD_ERROR_MESSAGE = "Couldn't load lists.";

/** List name rule (SPEC 5.5); the server stays the authority. */
export const LIST_NAME_MAX_LENGTH = 100;

/** `409` details of `POST` / `PUT /task-lists` (SPEC 4.5). */
export const DUPLICATE_LIST_NAME_MESSAGE = 'A list with this name already exists.';
export const LIST_LIMIT_MESSAGE = 'You can have at most 100 lists.';
const INBOX_RENAME_MESSAGE = 'The Inbox list cannot be renamed.';

/** Shown when a rename / delete got `404`: the list was deleted elsewhere (or is not the user's). */
export const LIST_GONE_MESSAGE = 'This list no longer exists.';

/** `409` from delete: the list changed on another device meanwhile; nothing was deleted (SPEC 4.5). */
export const DELETE_CONFLICT_MESSAGE =
  'This changed on another device. Please check and try again.';

/** Accessible count, e.g. "3 open tasks" (SPEC 6.2 Counts). */
export function openTaskCountLabel(count: number): string {
  return `${count} open ${count === 1 ? 'task' : 'tasks'}`;
}

/** A `409` from create / rename, shown at the name field. */
export function listConflictMessage(error: ApiError): string {
  const known = [DUPLICATE_LIST_NAME_MESSAGE, LIST_LIMIT_MESSAGE, INBOX_RENAME_MESSAGE];
  return error.detail && known.includes(error.detail) ? error.detail : DUPLICATE_LIST_NAME_MESSAGE;
}

/** A failed list request that is not about the name field. */
export function listErrorMessage(error: unknown): string {
  if (error instanceof NetworkError) {
    return error.kind === 'timeout'
      ? 'The server took too long to respond. Please try again.'
      : "Couldn't reach the server. Check your connection and try again.";
  }
  return 'Something went wrong. Please try again.';
}

/** `409` from delete (the dialog never sends the Inbox, so it is always a concurrent change). */
export function isDeleteConflict(error: unknown): boolean {
  return error instanceof ApiError && error.status === 409;
}

/** `404` from rename / delete (SPEC 4.1: missing or not owned; the `detail` text is not relied on). */
export function isListGone(error: unknown): boolean {
  return error instanceof ApiError && error.status === 404;
}
