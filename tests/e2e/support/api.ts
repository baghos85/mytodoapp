import { expect, type APIRequestContext } from '@playwright/test';

/** The subset of `TaskDto` / `TaskListDto` (SPEC 4.2) the tests read. */
interface TaskListSummary {
  id: string;
  isDefault: boolean;
}

interface TaskSummary {
  id: string;
  title: string;
}

/**
 * Test setup only (the journeys themselves use the UI): creates an undated task in the signed-in user's
 * Inbox through the API and returns it. Undated, so no test depends on the real current date.
 */
export async function createInboxTask(
  request: APIRequestContext,
  title: string,
): Promise<TaskSummary> {
  const listsResponse = await request.get('/api/v1/task-lists');
  expect(listsResponse.status(), 'GET /task-lists').toBe(200);
  const lists = (await listsResponse.json()) as { items: TaskListSummary[] };
  const inbox = lists.items.find((list) => list.isDefault);
  if (!inbox) throw new Error('The new user has no Inbox.');

  const created = await request.post(`/api/v1/task-lists/${inbox.id}/tasks`, {
    data: { title, dueDate: null, priority: 'medium' },
  });
  expect(created.status(), 'POST /task-lists/{id}/tasks').toBe(201);
  return (await created.json()) as TaskSummary;
}

/** Test setup only: marks a task as done through the API. */
export async function completeTask(request: APIRequestContext, taskId: string): Promise<void> {
  const response = await request.post(`/api/v1/tasks/${taskId}/complete`);
  expect(response.status(), 'POST /tasks/{id}/complete').toBe(204);
}
