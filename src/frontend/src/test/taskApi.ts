import { vi } from 'vitest';
import { compareCompletedTasks, compareOpenTasks } from '../features/tasks/taskCache';
import type { CreateTaskRequest, TaskDto, UpdateTaskRequest } from '../features/tasks/types';
import type { TaskListDto } from '../features/lists/types';
import { json, meHandler, noContent, problem, stubFetch, type StubRoutes } from './fetchStub';

/**
 * Deterministic time for task tests: tests run with TZ=America/Los_Angeles (vite.config.ts). At this
 * instant it is 20:00 on 28 Nov in Los Angeles but already 29 Nov in UTC, so a view that used UTC (or
 * parsed a date-only value as UTC) would show the wrong day.
 */
export const NOW = new Date('2026-11-29T04:00:00Z');
export const TIME_ZONE = 'America/Los_Angeles';
export const TODAY = '2026-11-28';

/** Fakes only `Date` (setTimeout stays real, so Testing Library's waits and user-event just work). */
export function fixClock(now: Date = NOW): void {
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(now);
}

export const inbox: TaskListDto = {
  id: '0193a1b2-0000-7000-8000-00000000a001',
  name: 'Inbox',
  isDefault: true,
  openTaskCount: 0,
  completedTaskCount: 0,
  createdAt: '2026-11-01T09:00:00Z',
  updatedAt: '2026-11-01T09:00:00Z',
};

export const workList: TaskListDto = {
  id: '0193a1b2-0000-7000-8000-00000000a002',
  name: 'Work',
  isDefault: false,
  openTaskCount: 0,
  completedTaskCount: 0,
  createdAt: '2026-11-02T09:00:00Z',
  updatedAt: '2026-11-02T09:00:00Z',
};

let nextTaskNumber = 1;

/** A `TaskDto` (SPEC 4.2) in the Inbox, open, Medium, due today unless overridden. */
export function makeTask(overrides: Partial<TaskDto> = {}): TaskDto {
  const number = nextTaskNumber++;
  return {
    id: `0193a1b2-0000-7000-8000-${String(number).padStart(12, '0')}`,
    listId: inbox.id,
    listName: inbox.name,
    title: `Task ${number}`,
    notes: null,
    dueDate: TODAY,
    priority: 'medium',
    isCompleted: false,
    completedAt: null,
    createdAt: `2026-11-20T09:00:${String(number % 60).padStart(2, '0')}Z`,
    updatedAt: '2026-11-20T09:00:00Z',
    dueTime: null,
    durationMinutes: null,
    ...overrides,
  };
}

interface TaskApiOptions {
  lists?: TaskListDto[];
  /**
   * `'fromTasks'` (default): like the server, each list's `openTaskCount` / `completedTaskCount` are
   * computed from `tasks` on every request, so they follow mutations. `'asGiven'`: the lists' own counts.
   */
  counts?: 'fromTasks' | 'asGiven';
  /** The server's "today" (it is the authority, SPEC 5.1). Change it to simulate midnight. */
  today?: () => string;
  truncated?: boolean;
  extra?: StubRoutes;
}

/**
 * An in-memory API for the task views and list views (SPEC 4.5–4.7) on top of `stubFetch`: the views are computed from
 * `tasks`, and create / update / delete / complete / uncomplete change it, so refetches after a mutation
 * see the new state. Override any route through `api.routes`.
 */
export function stubTaskApi(initial: TaskDto[], options: TaskApiOptions = {}) {
  const lists = options.lists ?? [inbox, workList];
  const today = options.today ?? (() => TODAY);
  const tasks = [...initial];
  const truncated = options.truncated ?? false;
  const zone = encodeURIComponent(TIME_ZONE);

  const collection = (items: TaskDto[]) => json({ items, truncated });
  const withCounts = (list: TaskListDto): TaskListDto => {
    if (options.counts === 'asGiven') return list;
    const own = tasks.filter((t) => t.listId === list.id);
    return {
      ...list,
      openTaskCount: own.filter((t) => !t.isCompleted).length,
      completedTaskCount: own.filter((t) => t.isCompleted).length,
    };
  };
  const routes: StubRoutes = {
    'GET /auth/me': meHandler(),
    'GET /task-lists': () => json({ items: lists.map(withCounts) }),
    [`GET /tasks/today?timeZone=${zone}`]: () =>
      collection(
        tasks
          .filter((t) => !t.isCompleted && t.dueDate !== null && t.dueDate <= today())
          .sort(compareOpenTasks),
      ),
    [`GET /tasks/upcoming?timeZone=${zone}`]: () =>
      collection(
        tasks
          .filter((t) => !t.isCompleted && t.dueDate !== null && t.dueDate > today())
          .sort(compareOpenTasks),
      ),
    'GET /tasks/completed': () =>
      collection(tasks.filter((t) => t.isCompleted).sort(compareCompletedTasks)),
  };

  const find = (id: string) => tasks.find((task) => task.id === id);
  const addTaskRoutes = (id: string) => {
    routes[`PUT /tasks/${id}`] = ({ body }) => {
      const task = find(id);
      if (!task) return problem(404);
      const request = body as UpdateTaskRequest;
      const list = lists.find((l) => l.id === request.listId);
      if (!list) return problem(404, { detail: 'List not found.' });
      Object.assign(task, { ...request, listName: list.name });
      return noContent();
    };
    routes[`DELETE /tasks/${id}`] = () => {
      const index = tasks.findIndex((task) => task.id === id);
      if (index < 0) return problem(404);
      tasks.splice(index, 1);
      return noContent();
    };
    routes[`POST /tasks/${id}/complete`] = () => {
      const task = find(id);
      if (!task) return problem(404);
      if (!task.isCompleted)
        Object.assign(task, { isCompleted: true, completedAt: NOW.toISOString() });
      return noContent();
    };
    routes[`POST /tasks/${id}/uncomplete`] = () => {
      const task = find(id);
      if (!task) return problem(404);
      Object.assign(task, { isCompleted: false, completedAt: null });
      return noContent();
    };
  };
  for (const task of tasks) addTaskRoutes(task.id);

  for (const list of lists) {
    routes[`GET /task-lists/${list.id}`] = () => json(withCounts(list));
    // List view (SPEC 4.6, endpoint 10; 5.4 orders).
    routes[`GET /task-lists/${list.id}/tasks?status=open`] = () =>
      collection(
        tasks.filter((t) => t.listId === list.id && !t.isCompleted).sort(compareOpenTasks),
      );
    routes[`GET /task-lists/${list.id}/tasks?status=completed`] = () =>
      collection(
        tasks.filter((t) => t.listId === list.id && t.isCompleted).sort(compareCompletedTasks),
      );
    routes[`POST /task-lists/${list.id}/tasks`] = ({ body }) => {
      const request = body as CreateTaskRequest;
      const task = makeTask({
        listId: list.id,
        listName: list.name,
        title: request.title,
        notes: request.notes ?? null,
        dueDate: request.dueDate ?? null,
        priority: request.priority ?? 'medium',
        dueTime: request.dueTime ?? null,
        durationMinutes: request.durationMinutes ?? null,
        createdAt: NOW.toISOString(),
      });
      tasks.push(task);
      addTaskRoutes(task.id);
      return json(task, 201);
    };
  }

  Object.assign(routes, options.extra);
  const api = stubFetch(routes);
  return {
    ...api,
    tasks,
    todayPath: `GET /tasks/today?timeZone=${zone}`,
    upcomingPath: `GET /tasks/upcoming?timeZone=${zone}`,
    listTasksPath: (listId: string, status: 'open' | 'completed') =>
      `GET /task-lists/${listId}/tasks?status=${status}`,
  };
}
