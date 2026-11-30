import type { TaskListDto, TaskListNameRequest } from '../features/lists/types';
import { json, meHandler, noContent, problem, stubFetch, type StubRoutes } from './fetchStub';
import { inbox, workList } from './taskApi';

export const NEW_LIST_ID = '0193a1b2-0000-7000-8000-00000000a0ff';

export function makeList(overrides: Partial<TaskListDto> = {}): TaskListDto {
  return { ...workList, ...overrides };
}

const sameName = (a: string, b: string) => a.trim().toLowerCase() === b.trim().toLowerCase();

/** Inbox first, then by name, case-insensitive (SPEC 5.4). */
function sorted(lists: readonly TaskListDto[]): TaskListDto[] {
  return [...lists].sort((a, b) =>
    a.isDefault !== b.isDefault
      ? Number(b.isDefault) - Number(a.isDefault)
      : a.name.toLowerCase().localeCompare(b.name.toLowerCase()),
  );
}

/**
 * An in-memory task-lists API (SPEC 4.5, endpoints 5–9, plus each list's empty task views, which the
 * list page loads) on top of `stubFetch`: create, rename and delete change `lists`, so refetches see
 * the new state. Duplicate names (case-insensitive, after trim) and the
 * Inbox give the documented `409`s; unknown ids give `404`. Override any route through `api.routes`.
 */
export function stubListApi(initial: TaskListDto[] = [inbox, workList], extra: StubRoutes = {}) {
  const lists = [...initial];
  const routes: StubRoutes = {
    'GET /auth/me': meHandler(),
    'GET /task-lists': () => json({ items: sorted(lists) }),
    'POST /task-lists': ({ body }) => {
      const { name } = body as TaskListNameRequest;
      if (lists.some((list) => sameName(list.name, name))) {
        return problem(409, { detail: 'A list with this name already exists.' });
      }
      if (lists.length >= 100) return problem(409, { detail: 'You can have at most 100 lists.' });
      const created: TaskListDto = {
        id: NEW_LIST_ID,
        name: name.trim(),
        isDefault: false,
        openTaskCount: 0,
        completedTaskCount: 0,
        createdAt: '2026-11-29T04:00:00Z',
        updatedAt: '2026-11-29T04:00:00Z',
      };
      lists.push(created);
      addListRoutes(created.id);
      return json(created, 201);
    },
  };

  const find = (id: string) => lists.find((list) => list.id === id);
  function addListRoutes(id: string) {
    routes[`GET /task-lists/${id}`] = () => {
      const list = find(id);
      return list ? json(list) : problem(404, { detail: 'List not found.' });
    };
    // The list page loads the list's tasks (SPEC 4.6, endpoint 10); lists here have none.
    for (const status of ['open', 'completed']) {
      routes[`GET /task-lists/${id}/tasks?status=${status}`] = () =>
        find(id)
          ? json({ items: [], truncated: false })
          : problem(404, { detail: 'List not found.' });
    }
    routes[`PUT /task-lists/${id}`] = ({ body }) => {
      const list = find(id);
      if (!list) return problem(404, { detail: 'List not found.' });
      if (list.isDefault) return problem(409, { detail: 'The Inbox list cannot be renamed.' });
      const { name } = body as TaskListNameRequest;
      if (lists.some((other) => other.id !== id && sameName(other.name, name))) {
        return problem(409, { detail: 'A list with this name already exists.' });
      }
      list.name = name.trim();
      return noContent();
    };
    routes[`DELETE /task-lists/${id}`] = () => {
      const index = lists.findIndex((list) => list.id === id);
      const list = lists[index];
      if (!list) return problem(404, { detail: 'List not found.' });
      if (list.isDefault) return problem(409, { detail: 'The Inbox list cannot be deleted.' });
      lists.splice(index, 1);
      return noContent();
    };
  }
  for (const list of lists) addListRoutes(list.id);

  Object.assign(routes, extra);
  return { ...stubFetch(routes), lists };
}
