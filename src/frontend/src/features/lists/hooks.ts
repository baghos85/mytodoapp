import {
  queryOptions,
  useMutation,
  useQuery,
  useQueryClient,
  type QueryClient,
} from '@tanstack/react-query';
import { queryKeys } from '../../shared/api/queryKeys';
import { createList, deleteList, getList, getLists, renameList } from './api';
import type { TaskListCollectionDto, TaskListDto, TaskListNameRequest } from './types';

/** All lists of the current user (`['lists']`). Shared by `useLists` and code that needs the Inbox. */
export const listsQuery = queryOptions({
  queryKey: queryKeys.lists.all,
  queryFn: ({ signal }) => getLists(signal),
});

export function useLists() {
  return useQuery(listsQuery);
}

/** One list (`['lists', id]`, SPEC 10.8). */
export function listQuery(listId: string) {
  return queryOptions({
    queryKey: queryKeys.lists.detail(listId),
    queryFn: ({ signal }) => getList(listId, signal),
  });
}

export function useList(listId: string) {
  return useQuery(listQuery(listId));
}

/** The Inbox (`isDefault`), which every user has (SPEC 3.4, ADR-012). */
export function findInbox(lists: readonly TaskListDto[]): TaskListDto | undefined {
  return lists.find((list) => list.isDefault);
}

/** Creates a list (SPEC 4.5) and waits for `['lists']` to refetch, so the new list is there at once. */
export function useCreateList() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (request: TaskListNameRequest) => createList(request),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: queryKeys.lists.all }),
  });
}

export interface RenameListVariables {
  listId: string;
  request: TaskListNameRequest;
}

/** Renames a list. `['lists']` is a prefix of `['lists', id]`, so both refetch (SPEC 10.8). */
export function useRenameList() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ listId, request }: RenameListVariables) => renameList(listId, request),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: queryKeys.lists.all }),
  });
}

/**
 * The deleted list's own queries (`['lists', id]`, `['tasks', 'list', id, *]`) are dropped instead of
 * refetched (they would only get `404`), and it leaves the cached `['lists']` at once.
 */
function forgetList(queryClient: QueryClient, listId: string): void {
  queryClient.removeQueries({ queryKey: queryKeys.lists.detail(listId), exact: true });
  queryClient.removeQueries({ queryKey: queryKeys.tasks.listAll(listId) });
  queryClient.setQueryData<TaskListCollectionDto>(queryKeys.lists.all, (current) =>
    current ? { ...current, items: current.items.filter((list) => list.id !== listId) } : current,
  );
}

/**
 * Deletes a list and all its tasks (SPEC 4.5). Invalidates `['lists']` (counts) and `['tasks']` (the
 * smart views showed its tasks) without waiting for the refetch, so the caller can navigate away at once.
 */
export function useDeleteList() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (listId: string) => deleteList(listId),
    onSuccess: (_data, listId) => {
      forgetList(queryClient, listId);
      void queryClient.invalidateQueries({ queryKey: queryKeys.lists.all });
      void queryClient.invalidateQueries({ queryKey: queryKeys.tasks.all });
    },
  });
}
