import { apiFetch } from '../../shared/api/client';
import type {
  CreateTaskRequest,
  ListTaskViewStatus,
  TaskCollectionDto,
  TaskDto,
  UpdateTaskRequest,
} from './types';

/** A task as the API (or the offline cache) sent it: older responses lack the time fields. */
type TaskResponse = Omit<TaskDto, 'dueTime' | 'durationMinutes'> &
  Partial<Pick<TaskDto, 'dueTime' | 'durationMinutes'>>;

interface TaskCollectionResponse {
  items: TaskResponse[];
  truncated: boolean;
}

/**
 * A response cached by the service worker before task times existed (up to 7 days, SPEC 7.5) has no
 * `dueTime` / `durationMinutes`: read them as `null` (ADR-037).
 */
export function toTaskDto(task: TaskResponse): TaskDto {
  return { ...task, dueTime: task.dueTime ?? null, durationMinutes: task.durationMinutes ?? null };
}

function toCollection(data: TaskCollectionResponse): TaskCollectionDto {
  return { ...data, items: data.items.map(toTaskDto) };
}

function getTasks(path: string, signal?: AbortSignal): Promise<TaskCollectionDto> {
  return apiFetch<TaskCollectionResponse>(path, { signal }).then(toCollection);
}

/**
 * `GET /task-lists/{listId}/tasks?status=` (SPEC 4.6, endpoint 10): one list's open or completed tasks,
 * sorted per SPEC 5.4. `404` when the list is missing or not owned.
 */
export function getListTasks(
  listId: string,
  status: ListTaskViewStatus,
  signal?: AbortSignal,
): Promise<TaskCollectionDto> {
  return getTasks(`/task-lists/${encodeURIComponent(listId)}/tasks?status=${status}`, signal);
}

/** `GET /tasks/today?timeZone=` (SPEC 4.7, endpoint 17): open tasks due today or earlier. */
export function getTodayTasks(timeZone: string, signal?: AbortSignal): Promise<TaskCollectionDto> {
  return getTasks(`/tasks/today?timeZone=${encodeURIComponent(timeZone)}`, signal);
}

/** `GET /tasks/upcoming?timeZone=` (SPEC 4.7, endpoint 18): open tasks due after today. */
export function getUpcomingTasks(
  timeZone: string,
  signal?: AbortSignal,
): Promise<TaskCollectionDto> {
  return getTasks(`/tasks/upcoming?timeZone=${encodeURIComponent(timeZone)}`, signal);
}

/** `GET /tasks/completed` (SPEC 4.7, endpoint 19): most recently completed first. */
export function getCompletedTasks(signal?: AbortSignal): Promise<TaskCollectionDto> {
  return getTasks('/tasks/completed', signal);
}

/** `POST /task-lists/{listId}/tasks` (SPEC 4.6, endpoint 11): `201` with the created `TaskDto`. */
export function createTask(listId: string, request: CreateTaskRequest): Promise<TaskDto> {
  return apiFetch<TaskResponse>(`/task-lists/${encodeURIComponent(listId)}/tasks`, {
    method: 'POST',
    body: request,
  }).then(toTaskDto);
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
