import type { DateOnly } from '../../shared/lib/dates';

/** JSON values of `TaskPriority` (SPEC 3.3). */
export type TaskPriority = 'low' | 'medium' | 'high';

export const TASK_PRIORITIES: readonly TaskPriority[] = ['low', 'medium', 'high'];

/** `TaskDto` (SPEC 4.2). Timestamps are ISO 8601 UTC strings, `dueDate` is `YYYY-MM-DD`. */
export interface TaskDto {
  id: string;
  listId: string;
  listName: string;
  title: string;
  notes: string | null;
  dueDate: DateOnly | null;
  priority: TaskPriority;
  isCompleted: boolean;
  completedAt: string | null;
  createdAt: string;
  updatedAt: string;
}

/** `TaskCollectionDto` (SPEC 4.2): at most 500 items; `truncated` means more exist (SPEC 4.1). */
export interface TaskCollectionDto {
  items: TaskDto[];
  truncated: boolean;
}

/**
 * `status` of `GET /task-lists/{listId}/tasks` as the list view uses it (SPEC 4.6, endpoint 10); the UI
 * never asks for `all`.
 */
export type ListTaskViewStatus = 'open' | 'completed';

/** `POST /task-lists/{listId}/tasks` body (SPEC 4.6, endpoint 11). */
export interface CreateTaskRequest {
  title: string;
  notes?: string | null;
  dueDate?: DateOnly | null;
  priority?: TaskPriority;
}

/** `PUT /tasks/{taskId}` body (SPEC 4.6, endpoint 13): every property present; `null` clears. */
export interface UpdateTaskRequest {
  title: string;
  notes: string | null;
  dueDate: DateOnly | null;
  priority: TaskPriority;
  listId: string;
}
