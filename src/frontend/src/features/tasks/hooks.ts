import {
  queryOptions,
  useMutation,
  useQuery,
  useQueryClient,
  type QueryClient,
} from '@tanstack/react-query';
import { useCallback } from 'react';
import { ApiError } from '../../shared/api/errors';
import { mutationKeys, queryKeys } from '../../shared/api/queryKeys';
import type { DateOnly } from '../../shared/lib/dates';
import { useToast } from '../../shared/ui/useToast';
import { findInbox, listsQuery } from '../lists/hooks';
import {
  completeTask,
  createTask,
  deleteTask,
  getCompletedTasks,
  getListTasks,
  getTodayTasks,
  getUpcomingTasks,
  uncompleteTask,
  updateTask,
} from './api';
import { toCompletionState, writeTaskToCache } from './taskCache';
import type { CreateTaskRequest, ListTaskViewStatus, TaskDto, UpdateTaskRequest } from './types';

/** Today view (SPEC 4.7). `today` is in the key so the view refetches after local midnight. */
export function useTodayTasks(timeZone: string, today: DateOnly) {
  return useQuery({
    queryKey: queryKeys.tasks.today(timeZone, today),
    queryFn: ({ signal }) => getTodayTasks(timeZone, signal),
  });
}

/** Upcoming view (SPEC 4.7). */
export function useUpcomingTasks(timeZone: string, today: DateOnly) {
  return useQuery({
    queryKey: queryKeys.tasks.upcoming(timeZone, today),
    queryFn: ({ signal }) => getUpcomingTasks(timeZone, signal),
  });
}

/** Completed view (SPEC 4.7). */
export function useCompletedTasks() {
  return useQuery({
    queryKey: queryKeys.tasks.completed,
    queryFn: ({ signal }) => getCompletedTasks(signal),
  });
}

/** One list's open or completed tasks (`['tasks', 'list', listId, status]`, SPEC 10.8). */
export function listTasksQuery(listId: string, status: ListTaskViewStatus) {
  return queryOptions({
    queryKey: queryKeys.tasks.list(listId, status),
    queryFn: ({ signal }) => getListTasks(listId, status, signal),
  });
}

/** List view (SPEC 4.6, endpoint 10). `enabled: false` defers the request, e.g. until expanded. */
export function useListTasks(listId: string, status: ListTaskViewStatus, enabled = true) {
  return useQuery({ ...listTasksQuery(listId, status), enabled });
}

/** Any task change: the views, list views and list counts are stale (SPEC 10.8). */
export function invalidateTaskData(queryClient: QueryClient): Promise<unknown> {
  return Promise.all([
    queryClient.invalidateQueries({ queryKey: queryKeys.tasks.all }),
    queryClient.invalidateQueries({ queryKey: queryKeys.lists.all }),
  ]);
}

/**
 * A create, save or delete got `404`: the task or its list is gone, so what is cached is wrong. Not
 * awaited, so the error shows at once.
 */
function refetchIfGone(queryClient: QueryClient, error: Error): void {
  if (error instanceof ApiError && error.status === 404) void invalidateTaskData(queryClient);
}

/** The Inbox could not be found in `GET /task-lists` (every user has one, so a server bug). */
export class InboxNotFoundError extends Error {
  constructor() {
    super('The Inbox list was not found.');
    this.name = 'InboxNotFoundError';
  }
}

export interface CreateTaskVariables {
  /** Target list; the Inbox when omitted (quick add, SPEC 6.3). */
  listId?: string;
  request: CreateTaskRequest;
}

/**
 * Creates a task, then waits for the invalidated views to refetch (SPEC 6.4), so the new row is there
 * when the mutation settles.
 */
export function useCreateTask() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async ({ listId, request }: CreateTaskVariables) => {
      let target = listId;
      if (target === undefined) {
        const lists = await queryClient.ensureQueryData(listsQuery);
        target = findInbox(lists.items)?.id;
        if (target === undefined) throw new InboxNotFoundError();
      }
      return createTask(target, request);
    },
    onSuccess: () => invalidateTaskData(queryClient),
    onError: (error) => refetchIfGone(queryClient, error),
  });
}

export interface UpdateTaskVariables {
  taskId: string;
  request: UpdateTaskRequest;
}

export function useUpdateTask() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ taskId, request }: UpdateTaskVariables) => updateTask(taskId, request),
    onSuccess: () => invalidateTaskData(queryClient),
    onError: (error) => refetchIfGone(queryClient, error),
  });
}

export function useDeleteTask() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (taskId: string) => deleteTask(taskId),
    onSuccess: () => invalidateTaskData(queryClient),
    onError: (error) => refetchIfGone(queryClient, error),
  });
}

interface CompletionVariables {
  /** The task as it was before this change; the request sets the opposite `isCompleted`. */
  task: TaskDto;
  /** The "Undo" toast of this change, dismissed if the request fails. */
  toastId?: string;
}

/**
 * Complete / uncomplete, optimistic (SPEC 6.4, 10.8): the row leaves (or joins) the cached views at once
 * and a 5 s toast offers "Undo". A failed request writes the previous state back and shows an error toast.
 *
 * All completion requests share one mutation scope, so they reach the server in click order (an Undo
 * never overtakes its own complete). Views refetch when the last one settled.
 */
export function useTaskCompletion() {
  const queryClient = useQueryClient();
  const { showToast, dismissToast } = useToast();

  const mutation = useMutation({
    mutationKey: mutationKeys.taskCompletion,
    scope: { id: 'task-completion' },
    mutationFn: ({ task }: CompletionVariables) =>
      task.isCompleted ? uncompleteTask(task.id) : completeTask(task.id),
    onMutate: async ({ task }) => {
      // A refetch already on its way would overwrite the optimistic state with the old one.
      await queryClient.cancelQueries({ queryKey: queryKeys.tasks.all });
      writeTaskToCache(queryClient, toCompletionState(task, !task.isCompleted, new Date()));
    },
    onError: (error, { task, toastId }) => {
      writeTaskToCache(queryClient, task);
      if (toastId) dismissToast(toastId);
      // 401: the session ended; the global handler clears everything and goes to sign-in.
      if (error instanceof ApiError && error.status === 401) return;
      showToast({
        message: task.isCompleted
          ? "Couldn't mark the task as not done. Please try again."
          : "Couldn't complete the task. Please try again.",
        tone: 'error',
      });
    },
    onSettled: () => {
      // Only the last pending one refetches, so a refetch can't bring back a row another click removed.
      if (queryClient.isMutating({ mutationKey: mutationKeys.taskCompletion }) <= 1) {
        return invalidateTaskData(queryClient);
      }
      return undefined;
    },
  });

  const { mutate } = mutation;

  /** Flips `task.isCompleted`, with an Undo toast that flips it back. */
  const toggle = useCallback(
    (task: TaskDto) => {
      const after = toCompletionState(task, !task.isCompleted, new Date());
      // Undo of an uncomplete (e.g. on /completed) calls `complete` again, so the server sets a new
      // `completedAt` (SPEC 4.6, endpoint 15): the task returns at the top of Completed, not at its old
      // place. Expected; `after.completedAt` is null, so the optimistic state uses "now" as well.
      const toastId = showToast({
        message: task.isCompleted ? 'Task marked as not done.' : 'Task completed.',
        action: { label: 'Undo', onAction: () => mutate({ task: after }) },
      });
      mutate({ task, toastId });
    },
    [mutate, showToast],
  );

  return { toggle, isPending: mutation.isPending };
}
