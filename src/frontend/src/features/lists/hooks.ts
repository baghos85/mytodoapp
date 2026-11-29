import {
  type Query,
  type QueryKey,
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

/**
 * Renames a list. `['lists']` is a prefix of `['lists', id]`, so both refetch; `['tasks']` too, because
 * every cached `TaskDto` carries its `listName` (SPEC 10.8).
 */
export function useRenameList() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ listId, request }: RenameListVariables) => renameList(listId, request),
    onSuccess: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.lists.all }),
        queryClient.invalidateQueries({ queryKey: queryKeys.tasks.all }),
      ]),
  });
}

/** `['lists', id]` or `['tasks', 'list', id, *]`: the deleted list's own queries. */
function isQueryOfList(queryKey: QueryKey, listId: string): boolean {
  const [root, second, third] = queryKey;
  return (
    (root === 'lists' && second === listId) ||
    (root === 'tasks' && second === 'list' && third === listId)
  );
}

/**
 * Drops the deleted list's own queries (they could only get `404`) and takes it out of the cached
 * `['lists']`. A query something still observes (the list page while it unmounts) is removed only once
 * its last observer is gone: removing an observed query makes the observer create and fetch a new one on
 * its next render (TanStack Query 5).
 */
function forgetList(queryClient: QueryClient, listId: string): void {
  const cache = queryClient.getQueryCache();
  const observed = new Set<Query>();
  for (const query of cache.findAll()) {
    if (!isQueryOfList(query.queryKey, listId)) continue;
    if (query.getObserversCount() === 0) cache.remove(query);
    else observed.add(query);
  }
  if (observed.size > 0) {
    const unsubscribe = cache.subscribe((event) => {
      if (event.type !== 'observerRemoved' || !observed.has(event.query)) return;
      if (event.query.getObserversCount() > 0) return;
      observed.delete(event.query);
      cache.remove(event.query);
      if (observed.size === 0) unsubscribe();
    });
  }
  queryClient.setQueryData<TaskListCollectionDto>(queryKeys.lists.all, (current) =>
    current ? { ...current, items: current.items.filter((list) => list.id !== listId) } : current,
  );
}

export interface DeleteListOptions {
  /**
   * Runs after the server deleted the list and before its queries are dropped, e.g. to navigate away
   * from the list's page. Part of the mutation, not of one `mutate` call, so it also runs when the
   * component that started the delete unmounted in the meantime.
   */
  onDeleted?: (listId: string) => void | Promise<void>;
}

/**
 * Deletes a list and all its tasks (SPEC 4.5). Then invalidates `['lists']` (counts) and `['tasks']` (the
 * smart views showed its tasks), except the deleted list's own queries, which are never refetched.
 */
export function useDeleteList({ onDeleted }: DeleteListOptions = {}) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (listId: string) => deleteList(listId),
    onSuccess: async (_data, listId) => {
      await onDeleted?.(listId);
      forgetList(queryClient, listId);
      const notOfList = (query: Query) => !isQueryOfList(query.queryKey, listId);
      void queryClient.invalidateQueries({ queryKey: queryKeys.lists.all, predicate: notOfList });
      void queryClient.invalidateQueries({ queryKey: queryKeys.tasks.all, predicate: notOfList });
    },
  });
}
