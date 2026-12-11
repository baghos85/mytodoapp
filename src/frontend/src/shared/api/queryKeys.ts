/**
 * TanStack Query keys (SPEC 10.8). Always build keys here so invalidation prefixes stay consistent:
 * any task mutation invalidates `queryKeys.tasks.all` + `queryKeys.lists.all`.
 */
export type ListTaskStatus = 'open' | 'completed' | 'all';

export const queryKeys = {
  me: ['auth', 'me'] as const,
  lists: {
    all: ['lists'] as const,
    detail: (listId: string) => ['lists', listId] as const,
  },
  tasks: {
    all: ['tasks'] as const,
    list: (listId: string, status: ListTaskStatus) => ['tasks', 'list', listId, status] as const,
    /** Prefix of every status of one list's view. */
    listAll: (listId: string) => ['tasks', 'list', listId] as const,
    /** `localDate` (YYYY-MM-DD) is part of the key so the view refetches after local midnight. */
    today: (timeZone: string, localDate: string) =>
      ['tasks', 'today', timeZone, localDate] as const,
    upcoming: (timeZone: string, localDate: string) =>
      ['tasks', 'upcoming', timeZone, localDate] as const,
    completed: ['tasks', 'completed'] as const,
    detail: (taskId: string) => ['tasks', 'detail', taskId] as const,
  },
  /** SPEC 11.14. */
  assistant: {
    all: ['assistant'] as const,
    conversation: ['assistant', 'conversation'] as const,
    status: ['assistant', 'status'] as const,
  },
};

/**
 * Mutation keys. `login` / `register`: the global `401` handler needs to recognise them (SPEC 10.8), a
 * `401` from signing in means wrong credentials, not an expired session. `taskCompletion`: complete /
 * uncomplete, so the last one to settle can refetch the views (see `features/tasks/hooks.ts`).
 */
export const mutationKeys = {
  login: ['auth', 'login'] as const,
  register: ['auth', 'register'] as const,
  taskCompletion: ['tasks', 'completion'] as const,
};
