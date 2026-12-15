import type { DateOnly, TimeOnly } from '../../shared/lib/dates';

/** JSON values of `TaskPriority` (SPEC 3.3). */
export type TaskPriority = 'low' | 'medium' | 'high';

export const TASK_PRIORITIES: readonly TaskPriority[] = ['low', 'medium', 'high'];

/**
 * `TaskDto` (SPEC 4.2). Timestamps are ISO 8601 UTC strings, `dueDate` is `YYYY-MM-DD`, `dueTime` is a
 * wall-clock `HH:mm` on `dueDate`. A response cached before task times has neither `dueTime` nor
 * `durationMinutes`; `api.ts` reads those as `null` (SPEC 7.5).
 */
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
  dueTime: TimeOnly | null;
  /** 5 to 1,440; only with a `dueTime`. */
  durationMinutes: number | null;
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
  /** Needs `dueDate` (SPEC 5.5). */
  dueTime?: TimeOnly | null;
  /** Needs `dueTime` (SPEC 5.5). */
  durationMinutes?: number | null;
}

/**
 * `PUT /tasks/{taskId}` body (SPEC 4.6, endpoint 13); `null` clears. The contract lets `dueTime` and
 * `durationMinutes` be missing (= keep the stored value, for app versions from before task times); this
 * app always sends them, so a save never depends on what is stored.
 */
export interface UpdateTaskRequest {
  title: string;
  notes: string | null;
  dueDate: DateOnly | null;
  priority: TaskPriority;
  listId: string;
  dueTime: TimeOnly | null;
  durationMinutes: number | null;
}
