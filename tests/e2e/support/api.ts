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

/**
 * Test setup only: creates lists with these names through the API (in small parallel batches, so 99
 * lists don't take long). The rate limit applies to the auth endpoints only (SPEC 5.6).
 */
export async function createLists(request: APIRequestContext, names: readonly string[]): Promise<void> {
  const batchSize = 10;
  for (let start = 0; start < names.length; start += batchSize) {
    await Promise.all(
      names.slice(start, start + batchSize).map(async (name) => {
        const response = await request.post('/api/v1/task-lists', { data: { name } });
        expect(response.status(), `POST /task-lists (${name})`).toBe(201);
      }),
    );
  }
}

/** Test setup only: creates one list through the API and returns its id. */
export async function createList(request: APIRequestContext, name: string): Promise<{ id: string }> {
  const response = await request.post('/api/v1/task-lists', { data: { name } });
  expect(response.status(), `POST /task-lists (${name})`).toBe(201);
  return (await response.json()) as { id: string };
}

/** Test setup only: creates an undated task in the list `listId` through the API. */
export async function createTaskInList(
  request: APIRequestContext,
  listId: string,
  title: string,
): Promise<TaskSummary> {
  const response = await request.post(`/api/v1/task-lists/${listId}/tasks`, {
    data: { title, dueDate: null, priority: 'medium' },
  });
  expect(response.status(), 'POST /task-lists/{id}/tasks').toBe(201);
  return (await response.json()) as TaskSummary;
}
