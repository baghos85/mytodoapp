import { queryOptions, useQuery } from '@tanstack/react-query';
import { queryKeys } from '../../shared/api/queryKeys';
import { getLists } from './api';
import type { TaskListDto } from './types';

/** All lists of the current user (`['lists']`). Shared by `useLists` and code that needs the Inbox. */
export const listsQuery = queryOptions({
  queryKey: queryKeys.lists.all,
  queryFn: ({ signal }) => getLists(signal),
});

export function useLists() {
  return useQuery(listsQuery);
}

/** The Inbox (`isDefault`), which every user has (SPEC 3.4, ADR-012). */
export function findInbox(lists: readonly TaskListDto[]): TaskListDto | undefined {
  return lists.find((list) => list.isDefault);
}
