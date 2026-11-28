import { apiFetch } from '../../shared/api/client';
import type { TaskListCollectionDto } from './types';

/** `GET /task-lists` (SPEC 4.5, endpoint 5). */
export function getLists(signal?: AbortSignal): Promise<TaskListCollectionDto> {
  return apiFetch<TaskListCollectionDto>('/task-lists', { signal });
}
