import { apiFetch } from '../../shared/api/client';
import type { TaskListCollectionDto, TaskListDto, TaskListNameRequest } from './types';

/** `GET /task-lists` (SPEC 4.5, endpoint 5). */
export function getLists(signal?: AbortSignal): Promise<TaskListCollectionDto> {
  return apiFetch<TaskListCollectionDto>('/task-lists', { signal });
}

/** `GET /task-lists/{listId}` (SPEC 4.5, endpoint 6). `404` when missing or not owned. */
export function getList(listId: string, signal?: AbortSignal): Promise<TaskListDto> {
  return apiFetch<TaskListDto>(`/task-lists/${encodeURIComponent(listId)}`, { signal });
}

/** `POST /task-lists` (SPEC 4.5, endpoint 7): `201` with the created `TaskListDto`. */
export function createList(request: TaskListNameRequest): Promise<TaskListDto> {
  return apiFetch<TaskListDto>('/task-lists', { method: 'POST', body: request });
}

/** `PUT /task-lists/{listId}` (SPEC 4.5, endpoint 8): rename, `204`. */
export function renameList(listId: string, request: TaskListNameRequest): Promise<void> {
  return apiFetch<undefined>(`/task-lists/${encodeURIComponent(listId)}`, {
    method: 'PUT',
    body: request,
  });
}

/** `DELETE /task-lists/{listId}` (SPEC 4.5, endpoint 9): deletes the list and all its tasks, `204`. */
export function deleteList(listId: string): Promise<void> {
  return apiFetch<undefined>(`/task-lists/${encodeURIComponent(listId)}`, { method: 'DELETE' });
}
