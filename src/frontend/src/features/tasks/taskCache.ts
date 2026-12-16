import type { QueryClient, QueryKey } from '@tanstack/react-query';
import { queryKeys } from '../../shared/api/queryKeys';
import type { TaskCollectionDto, TaskDto, TaskPriority } from './types';

/**
 * Optimistic cache updates for complete / uncomplete (SPEC 6.4, 10.8). The server stays the authority:
 * every change here is followed by an invalidation of `['tasks']` once the request settled.
 */

const PRIORITY_RANK: Record<TaskPriority, number> = { low: 1, medium: 2, high: 3 };

/**
 * The final `id` tie-breaker compares the id strings. That only approximates the server's order: SQL Server
 * sorts `uniqueidentifier` by byte groups, not as text (SPEC 5.4). Tasks that tie on every other key may
 * briefly sit in a different order; the refetch after the request settled restores the server order.
 */
function compareText(a: string, b: string): number {
  if (a < b) return -1;
  return a > b ? 1 : 0;
}

/**
 * Open tasks (SPEC 5.4): `dueDate` asc (none last), timed before untimed, `dueTime` asc, `priority` desc,
 * `createdAt` asc, `id` asc (string order, an approximation of the server's `uniqueidentifier` order, see
 * `compareText`).
 */
export function compareOpenTasks(a: TaskDto, b: TaskDto): number {
  if (a.dueDate !== b.dueDate) {
    if (a.dueDate === null) return 1;
    if (b.dueDate === null) return -1;
    return compareText(a.dueDate, b.dueDate);
  }
  if (a.dueTime !== b.dueTime) {
    if (a.dueTime === null) return 1;
    if (b.dueTime === null) return -1;
    // `HH:mm` (two digits each) sorts as text in time order.
    return compareText(a.dueTime, b.dueTime);
  }
  return (
    PRIORITY_RANK[b.priority] - PRIORITY_RANK[a.priority] ||
    Date.parse(a.createdAt) - Date.parse(b.createdAt) ||
    compareText(a.id, b.id)
  );
}

/**
 * Completed tasks (SPEC 5.4): `completedAt` desc, then `id` asc (string order, an approximation of the
 * server's `uniqueidentifier` order, see `compareText`).
 */
export function compareCompletedTasks(a: TaskDto, b: TaskDto): number {
  const at = (task: TaskDto) => (task.completedAt ? Date.parse(task.completedAt) : 0);
  return at(b) - at(a) || compareText(a.id, b.id);
}

type Membership = 'open' | 'completed' | 'any';

/** List view `status=all` (SPEC 5.4): open tasks first (open order), then completed (completed order). */
export function compareAllTasks(a: TaskDto, b: TaskDto): number {
  if (a.isCompleted !== b.isCompleted) return a.isCompleted ? 1 : -1;
  return a.isCompleted ? compareCompletedTasks(a, b) : compareOpenTasks(a, b);
}

const COMPARERS: Record<Membership, (a: TaskDto, b: TaskDto) => number> = {
  open: compareOpenTasks,
  completed: compareCompletedTasks,
  any: compareAllTasks,
};

function isCollection(data: unknown): data is TaskCollectionDto {
  return typeof data === 'object' && data !== null && 'items' in data && Array.isArray(data.items);
}

function isTask(data: unknown): data is TaskDto {
  return typeof data === 'object' && data !== null && 'id' in data && 'isCompleted' in data;
}

/** Which tasks a cached view holds, or `undefined` if the task can't be in it at all. */
function membership(key: QueryKey, task: TaskDto): Membership | undefined {
  const [, view, a, b] = key;
  switch (view) {
    case 'today':
      return task.dueDate !== null && typeof b === 'string' && task.dueDate <= b
        ? 'open'
        : undefined;
    case 'upcoming':
      return task.dueDate !== null && typeof b === 'string' && task.dueDate > b
        ? 'open'
        : undefined;
    case 'completed':
      return 'completed';
    case 'list':
      if (a !== task.listId) return undefined;
      if (b === 'open' || b === 'completed') return b;
      return 'any';
    default:
      return undefined;
  }
}

/** `data` of the cached view `key` after `task` changed to its current state (pure). */
export function withTaskState(key: QueryKey, data: TaskCollectionDto, task: TaskDto) {
  const without = data.items.filter((item) => item.id !== task.id);
  const kind = membership(key, task);
  const belongs =
    kind === 'any' ||
    (kind === 'open' && !task.isCompleted) ||
    (kind === 'completed' && task.isCompleted);

  if (kind === undefined || !belongs) {
    return without.length === data.items.length ? data : { ...data, items: without };
  }
  // Updated in place or newly joining (e.g. moved into this list): either way, at its sort position.
  return { ...data, items: [...without, task].sort(COMPARERS[kind]) };
}

/** `task` (as it was before) after complete (`completed = true`) or uncomplete. */
export function toCompletionState(task: TaskDto, completed: boolean, now: Date): TaskDto {
  return {
    ...task,
    isCompleted: completed,
    completedAt: completed ? (task.completedAt ?? now.toISOString()) : null,
  };
}

/**
 * Writes `task` into every cached task query: it leaves views it no longer belongs to and joins (in sort
 * order) the ones it now belongs to.
 */
export function writeTaskToCache(queryClient: QueryClient, task: TaskDto): void {
  for (const [key, data] of queryClient.getQueriesData({ queryKey: queryKeys.tasks.all })) {
    if (isCollection(data)) {
      const next = withTaskState(key, data, task);
      if (next !== data) queryClient.setQueryData(key, next);
    } else if (isTask(data) && data.id === task.id && key[1] === 'detail') {
      queryClient.setQueryData(key, task);
    }
  }
}
