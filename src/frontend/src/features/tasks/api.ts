import { apiFetch } from '../../shared/api/client';
import type {
  CreateTaskRequest,
  ListTaskViewStatus,
  TaskCollectionDto,
  TaskDto,
  UpdateTaskRequest,
} from './types';

/**
 * `GET /task-lists/{listId}/tasks?status=` (SPEC 4.6, endpoint 10): one list's open or completed tasks,
 * sorted per SPEC 5.4. `404` when the list is missing or not owned.
 */
export function getListTasks(
  listId: string,
  status: ListTaskViewStatus,
  signal?: AbortSignal,
): Promise<TaskCollectionDto> {
  return apiFetch<TaskCollectionDto>(
    `/task-lists/${encodeURIComponent(listId)}/tasks?status=${status}`,
    { signal },
  );
}

/** `GET /tasks/today?timeZone=` (SPEC 4.7, endpoint 17): open tasks due today or earlier. */
export function getTodayTasks(timeZone: string, signal?: AbortSignal): Promise<TaskCollectionDto> {
  return apiFetch<TaskCollectionDto>(`/tasks/today?timeZone=${encodeURIComponent(timeZone)}`, {
    signal,
  });
}

/** `GET /tasks/upcoming?timeZone=` (SPEC 4.7, endpoint 18): open tasks due after today. */
export function getUpcomingTasks(
  timeZone: string,
  signal?: AbortSignal,
): Promise<TaskCollectionDto> {
  return apiFetch<TaskCollectionDto>(`/tasks/upcoming?timeZone=${encodeURIComponent(timeZone)}`, {
    signal,
  });
}

/** `GET /tasks/completed` (SPEC 4.7, endpoint 19): most recently completed first. */
export function getCompletedTasks(signal?: AbortSignal): Promise<TaskCollectionDto> {
  return apiFetch<TaskCollectionDto>('/tasks/completed', { signal });
}

/** `POST /task-lists/{listId}/tasks` (SPEC 4.6, endpoint 11): `201` with the created `TaskDto`. */
export function createTask(listId: string, request: CreateTaskRequest): Promise<TaskDto> {
  return apiFetch<TaskDto>(`/task-lists/${encodeURIComponent(listId)}/tasks`, {
    method: 'POST',
    body: request,
  });
}

/** `PUT /tasks/{taskId}` (SPEC 4.6, endpoint 13): `204`. Moves the task if `listId` changed. */
export function updateTask(taskId: string, request: UpdateTaskRequest): Promise<void> {
  return apiFetch<undefined>(`/tasks/${encodeURIComponent(taskId)}`, {
    method: 'PUT',
    body: request,
  });
}

/** `DELETE /tasks/{taskId}` (SPEC 4.6, endpoint 14): `204`. */
export function deleteTask(taskId: string): Promise<void> {
  return apiFetch<undefined>(`/tasks/${encodeURIComponent(taskId)}`, { method: 'DELETE' });
}

/** `POST /tasks/{taskId}/complete` (SPEC 4.6, endpoint 15): `204`, idempotent. */
export function completeTask(taskId: string): Promise<void> {
  return apiFetch<undefined>(`/tasks/${encodeURIComponent(taskId)}/complete`, { method: 'POST' });
}

/** `POST /tasks/{taskId}/uncomplete` (SPEC 4.6, endpoint 16): `204`, idempotent. */
export function uncompleteTask(taskId: string): Promise<void> {
  return apiFetch<undefined>(`/tasks/${encodeURIComponent(taskId)}/uncomplete`, {
    method: 'POST',
  });
}
