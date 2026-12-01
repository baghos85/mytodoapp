import { act, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { queryKeys } from '../../shared/api/queryKeys';
import { formatDateOnly } from '../../shared/lib/dates';
import { json, problem } from '../../test/fetchStub';
import { renderApp, renderRoute } from '../../test/renderWithProviders';
import { fixClock, inbox, makeTask, NOW, stubTaskApi, TODAY, workList } from '../../test/taskApi';
import { setViewportWidth, viewports } from '../../test/viewport';
import type { TaskDto } from '../tasks/types';

const EMPTY = 'No tasks in this list. Add one above.';
const NOT_FOUND = "This list doesn't exist.";
const DELETE_CONFLICT = 'This changed on another device. Please check and try again.';
const OFFLINE_TASKS = "You're offline. You need a connection to change tasks.";
const OFFLINE_LISTS = "You're offline. You need a connection to change lists.";

const workTask = (overrides: Partial<TaskDto> = {}) =>
  makeTask({ listId: workList.id, listName: workList.name, ...overrides });

function main() {
  return within(screen.getByRole('main'));
}

async function renderList(listId = workList.id, name = workList.name) {
  const result = renderRoute(`/lists/${listId}`);
  await screen.findByRole('heading', { level: 1, name });
  return result;
}

function openSection() {
  return screen.getByRole('button', { name: /^Completed/ });
}

async function openDeleteDialog(user: Awaited<ReturnType<typeof renderList>>['user']) {
  await user.click(screen.getByRole('button', { name: 'List actions' }));
  await user.click(screen.getByRole('button', { name: 'Delete' }));
  return screen.findByRole('dialog', { name: 'Delete list' });
}

function goOffline() {
  vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false);
  window.dispatchEvent(new Event('offline'));
}

/** Lets the test decide when the server answers `key`. */
function holdRoute(api: ReturnType<typeof stubTaskApi>, key: string) {
  const original = api.routes[key];
  let release: () => Promise<void> = async () => undefined;
  api.routes[key] = (request) =>
    new Promise<Response>((resolve) => {
      release = async () => {
        if (original) resolve(await original(request));
      };
    });
  return () => release();
}

// Lazy route modules this file renders or navigates to (see docs/LEARNINGS.md, router.test.tsx).
beforeAll(async () => {
  await Promise.all([import('./ListPage'), import('./ListsPage'), import('../views/TodayPage')]);
}, 30_000);

beforeEach(() => {
  fixClock();
});

afterEach(() => {
  vi.useRealTimers();
});

describe('ListPage', () => {
  it('ListPage_Loaded_ShowsNameAsHeadingAndTitleAndOpenTasksInApiOrder', async () => {
    const api = stubTaskApi([
      workTask({ title: 'No date', dueDate: null, priority: 'high' }),
      workTask({ title: 'Overdue one', dueDate: '2026-11-20', priority: 'low' }),
      workTask({ title: 'Due later', dueDate: '2026-12-15' }),
      workTask({ title: 'Due tomorrow', dueDate: '2026-11-29' }),
      workTask({ title: 'Due today', dueDate: TODAY }),
      makeTask({ title: 'Inbox task' }),
    ]);
    await renderList();

    const rows = await main().findAllByRole('listitem');
    expect(rows.map((row) => within(row).getByRole('button').textContent)).toEqual([
      'Overdue one',
      'Due today',
      'Due tomorrow',
      'Due later',
      'No date',
    ]);
    expect(rows[0]).toHaveTextContent(`Overdue · ${formatDateOnly('2026-11-20')}`);
    expect(rows[0]).toHaveTextContent('Priority: Low');
    expect(rows[1]).toHaveTextContent('Due today');
    expect(rows[1]).not.toHaveTextContent('Overdue');
    expect(rows[2]).toHaveTextContent('Due tomorrow');
    expect(rows[3]).toHaveTextContent(`Due ${formatDateOnly('2026-12-15')}`);
    expect(rows[4]).toHaveTextContent('Priority: High');
    expect(rows[4]).not.toHaveTextContent('Due');
    // The list is the page: rows don't repeat its name.
    expect(rows[4]).not.toHaveTextContent('List: Work');
    expect(api.callsTo(api.listTasksPath(workList.id, 'open'))).toHaveLength(1);
    await waitFor(() => expect(document.title).toBe('Work · MyTodoApp'));
  });

  it('ListPage_Mobile_TopBarShowsListNameAndRouteTitleReturnsAfterLeaving', async () => {
    setViewportWidth(viewports.mobile);
    stubTaskApi([]);
    const { router } = await renderList();

    const topBar = screen.getByRole('banner');
    await waitFor(() => expect(topBar).toHaveTextContent('Work'));

    await act(() => router.navigate('/today'));
    await screen.findByRole('heading', { level: 1, name: 'Today' });
    await waitFor(() => expect(screen.getByRole('banner')).toHaveTextContent('Today'));
    await waitFor(() => expect(document.title).toBe('Today · MyTodoApp'));
  });

  it('ListPage_NotesWithMarkup_RendersPlainText', async () => {
    stubTaskApi([workTask({ title: 'Read', notes: '<b>not bold</b>' })]);
    await renderList();

    const row = await main().findByRole('listitem');
    expect(row).toHaveTextContent('<b>not bold</b>');
    expect(row.querySelector('b')).toBeNull();
  });

  it('ListPage_NoOpenTasks_ShowsEmptyState', async () => {
    stubTaskApi([]);
    await renderList();

    expect(await screen.findByText(EMPTY)).toBeInTheDocument();
  });

  it('ListPage_Loading_ShowsSkeleton', async () => {
    const api = stubTaskApi([]);
    api.routes[api.listTasksPath(workList.id, 'open')] = () =>
      new Promise<Response>(() => undefined);
    await renderList();

    expect(await screen.findByText('Loading tasks…')).toBeInTheDocument();
  });

  it('ListPage_LoadFails_ShowsErrorAndRetryLoadsAgain', async () => {
    const api = stubTaskApi([workTask({ title: 'Buy milk' })]);
    const key = api.listTasksPath(workList.id, 'open');
    const working = api.routes[key];
    api.routes[key] = () => problem(500);
    const { user } = await renderList();

    expect(await screen.findByRole('alert')).toHaveTextContent("Couldn't load tasks.");
    if (working) api.routes[key] = working;
    await user.click(screen.getByRole('button', { name: 'Retry' }));

    expect(await screen.findByRole('button', { name: 'Buy milk' })).toBeInTheDocument();
  });

  it('ListPage_ListLoadFails_ShowsErrorAndRetryLoadsTheList', async () => {
    const api = stubTaskApi([]);
    const key = `GET /task-lists/${workList.id}`;
    const working = api.routes[key];
    api.routes[key] = () => problem(503);
    const { user } = renderRoute(`/lists/${workList.id}`);

    expect(await screen.findByRole('alert')).toHaveTextContent("Couldn't load tasks.");
    expect(screen.getByRole('heading', { level: 1, name: 'List' })).toBeInTheDocument();
    if (working) api.routes[key] = working;
    await user.click(screen.getByRole('button', { name: 'Retry' }));

    expect(await screen.findByRole('heading', { level: 1, name: 'Work' })).toBeInTheDocument();
  });

  it.each([
    ['unknown or other user', '0193a1b2-0000-7000-8000-00000000beef'],
    ['malformed', 'not-a-guid'],
  ])('ListPage_404_%s_ShowsNotFoundWithLinkToTodayAndNoData', async (_case, listId) => {
    // The server answers 404 for missing, not owned and malformed ids alike (SPEC 4.1).
    stubTaskApi([], {
      extra: {
        [`GET /task-lists/${listId}`]: () => problem(404),
        [`GET /task-lists/${listId}/tasks?status=open`]: () => problem(404),
      },
    });
    renderRoute(`/lists/${listId}`);

    expect(await screen.findByRole('heading', { level: 1, name: NOT_FOUND })).toBeInTheDocument();
    expect(main().getByRole('link', { name: 'Go to Today' })).toHaveAttribute('href', '/today');
    expect(main().queryByRole('listitem')).not.toBeInTheDocument();
    expect(main().queryByLabelText(/Add a task/)).not.toBeInTheDocument();
    await waitFor(() => expect(document.title).toBe('List not found · MyTodoApp'));
  });

  it('ListPage_TasksAnswer404AlthoughListLoaded_ShowsNotFoundNotTheList', async () => {
    const api = stubTaskApi([workTask({ title: 'Secret' })]);
    api.routes[api.listTasksPath(workList.id, 'open')] = () => problem(404);
    renderRoute(`/lists/${workList.id}`);

    expect(await screen.findByRole('heading', { level: 1, name: NOT_FOUND })).toBeInTheDocument();
    expect(screen.queryByText('Secret')).not.toBeInTheDocument();
  });

  it('ListPage_404AfterNavigation_KeepsFocusOnThePageHeading', async () => {
    const listId = '0193a1b2-0000-7000-8000-00000000beef';
    const api = stubTaskApi([], {
      extra: {
        [`GET /task-lists/${listId}`]: () => problem(404),
        [`GET /task-lists/${listId}/tasks?status=open`]: () =>
          new Promise<Response>(() => undefined),
      },
    });
    const release = holdRoute(api, `GET /task-lists/${listId}`);
    const { router } = await renderList();

    await act(() => router.navigate(`/lists/${listId}`));
    const loading = await screen.findByRole('heading', { level: 1, name: 'List' });
    await waitFor(() => expect(loading).toHaveFocus());
    await waitFor(() => expect(api.callsTo(`GET /task-lists/${listId}`)).toHaveLength(1));
    await act(release);

    const heading = await screen.findByRole('heading', { level: 1, name: NOT_FOUND });
    // The same element stays focused: focus did not drop to <body>.
    expect(heading).toBe(loading);
    expect(heading).toHaveFocus();
  });

  it('ListPage_CompletedAnswers404_ShowsNotFoundNotALoadError', async () => {
    const api = stubTaskApi([workTask({ title: 'Open' })]);
    api.routes[api.listTasksPath(workList.id, 'completed')] = () => problem(404);
    const { user } = await renderList();
    await screen.findByRole('button', { name: 'Open' });

    await user.click(openSection());

    expect(await screen.findByRole('heading', { level: 1, name: NOT_FOUND })).toBeInTheDocument();
    expect(screen.queryByText("Couldn't load tasks.")).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Open' })).not.toBeInTheDocument();
    expect(screen.getByRole('heading', { level: 1, name: NOT_FOUND })).toHaveFocus();
  });

  it('ListPage_WentOfflineThenOpenedNeverLoadedList_ShowsNotAvailableOffline', async () => {
    const api = stubTaskApi([]);
    // Production query defaults (one retry on network errors, `offlineFirst`).
    const { router } = renderApp('/today');
    await screen.findByRole('heading', { level: 1, name: 'Today' });
    // The browser reported `offline` (TanStack's onlineManager follows it). A paused retry would keep
    // the never-loaded list on its skeleton.
    act(goOffline);
    const failed = () => Promise.reject(new TypeError('Failed to fetch'));
    api.routes[`GET /task-lists/${workList.id}`] = failed;
    api.routes[api.listTasksPath(workList.id, 'open')] = failed;

    await act(() => router.navigate(`/lists/${workList.id}`));

    expect(await screen.findByText("This page isn't available offline.")).toBeInTheDocument();
    expect(screen.queryByText('Loading tasks…')).not.toBeInTheDocument();
    expect(api.callsTo(`GET /task-lists/${workList.id}`)).toHaveLength(1);
  });

  it('ListPage_Inbox_HasNoMenu', async () => {
    stubTaskApi([makeTask({ title: 'Inbox task' })]);
    await renderList(inbox.id, 'Inbox');
    await screen.findByRole('button', { name: 'Inbox task' });

    expect(screen.queryByRole('button', { name: 'List actions' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Rename' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Delete' })).not.toBeInTheDocument();
  });

  it('ListMenu_Keyboard_OpensWithItemsAndEscClosesAndReturnsFocus', async () => {
    stubTaskApi([]);
    const { user } = await renderList();
    const menuButton = screen.getByRole('button', { name: 'List actions' });
    expect(menuButton).toHaveAttribute('aria-expanded', 'false');

    menuButton.focus();
    await user.keyboard('{Enter}');

    expect(menuButton).toHaveAttribute('aria-expanded', 'true');
    await user.tab();
    expect(screen.getByRole('button', { name: 'Rename' })).toHaveFocus();
    expect(screen.getByRole('button', { name: 'Delete' })).toBeVisible();
    await user.keyboard('{Escape}');
    expect(menuButton).toHaveAttribute('aria-expanded', 'false');
    expect(menuButton).toHaveFocus();
  });

  it('ListMenu_Rename_UpdatesHeadingAndTitle', async () => {
    let renamed = false;
    const api = stubTaskApi([], {
      extra: {
        [`PUT /task-lists/${workList.id}`]: () => {
          renamed = true;
          return new Response(null, { status: 204 });
        },
      },
    });
    api.routes[`GET /task-lists/${workList.id}`] = () =>
      json(renamed ? { ...workList, name: 'Office' } : workList);
    const { user } = await renderList();

    await user.click(screen.getByRole('button', { name: 'List actions' }));
    await user.click(screen.getByRole('button', { name: 'Rename' }));
    const dialog = await screen.findByRole('dialog', { name: 'Rename list' });
    const name = within(dialog).getByLabelText('Name');
    await user.clear(name);
    await user.type(name, 'Office{Enter}');

    expect(await screen.findByRole('heading', { level: 1, name: 'Office' })).toBeInTheDocument();
    expect(api.callsTo(`PUT /task-lists/${workList.id}`)[0]?.body).toEqual({ name: 'Office' });
    await waitFor(() => expect(document.title).toBe('Office · MyTodoApp'));
  });

  it('ListMenu_Delete_ConfirmsDeletesAndGoesToLists', async () => {
    const api = stubTaskApi(
      [workTask({ title: 'Done', isCompleted: true, completedAt: '2026-11-28T10:00:00Z' })],
      {
        extra: {
          [`DELETE /task-lists/${workList.id}`]: () => new Response(null, { status: 204 }),
        },
      },
    );
    const { user, router, queryClient } = await renderList();
    // Every query of this list is loaded and observed before deleting (SPEC 10.8 keys).
    await user.click(openSection());
    await screen.findByRole('checkbox', { name: 'Done' });

    await user.click(screen.getByRole('button', { name: 'List actions' }));
    await user.click(screen.getByRole('button', { name: 'Delete' }));
    const dialog = await screen.findByRole('dialog', { name: 'Delete list' });
    // One completed task, none open: counted from the list, singular (SPEC 6.3).
    expect(dialog).toHaveTextContent("Delete list 'Work' and its 1 task? This can't be undone.");
    await user.click(within(dialog).getByRole('button', { name: 'Delete' }));

    expect(await screen.findByRole('heading', { level: 1, name: 'Lists' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/lists');
    expect(api.callsTo(`DELETE /task-lists/${workList.id}`)).toHaveLength(1);
    // Dropping the list's queries runs after the navigation: wait for it before counting requests.
    const cache = queryClient.getQueryCache();
    await waitFor(() => {
      expect(cache.findAll({ queryKey: queryKeys.tasks.listAll(workList.id) })).toHaveLength(0);
      expect(cache.findAll({ queryKey: queryKeys.lists.detail(workList.id) })).toHaveLength(0);
    });
    // The deleted list's page was left before its queries were dropped: never refetched (no 404).
    expect(api.callsTo(`GET /task-lists/${workList.id}`)).toHaveLength(1);
    expect(api.callsTo(api.listTasksPath(workList.id, 'open'))).toHaveLength(1);
    expect(api.callsTo(api.listTasksPath(workList.id, 'completed'))).toHaveLength(1);
  });

  it('ListMenu_Delete409TaskAddedElsewhere_DialogAndPageBehindItShowTheCurrentTasks', async () => {
    const api = stubTaskApi([workTask({ title: 'Seen before' })]);
    api.routes[`DELETE /task-lists/${workList.id}`] = () => {
      api.tasks.push(workTask({ title: 'Added elsewhere' }));
      return problem(409);
    };
    const { user } = await renderList();
    await screen.findByRole('button', { name: 'Seen before' });
    const dialog = await openDeleteDialog(user);
    expect(dialog).toHaveTextContent("Delete list 'Work' and its 1 task?");

    await user.click(within(dialog).getByRole('button', { name: 'Delete' }));

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(DELETE_CONFLICT);
    await waitFor(() => expect(dialog).toHaveTextContent("Delete list 'Work' and its 2 tasks?"));
    expect(await screen.findByRole('button', { name: 'Added elsewhere' })).toBeInTheDocument();
    expect(dialog).toHaveAttribute('open');
  });

  it('ListMenu_Delete409ListDeletedElsewhere_ShowsNotFoundWithoutDialogAndFocusesHeading', async () => {
    const api = stubTaskApi([workTask({ title: 'Open' })]);
    api.routes[`DELETE /task-lists/${workList.id}`] = () => {
      const gone = () => problem(404, { detail: 'List not found.' });
      api.routes[`GET /task-lists/${workList.id}`] = gone;
      api.routes[api.listTasksPath(workList.id, 'open')] = gone;
      return problem(409);
    };
    const { user, router } = await renderList();
    await screen.findByRole('button', { name: 'Open' });
    const dialog = await openDeleteDialog(user);

    await user.click(within(dialog).getByRole('button', { name: 'Delete' }));

    const heading = await screen.findByRole('heading', { level: 1, name: NOT_FOUND });
    await waitFor(() => expect(heading).toHaveFocus());
    expect(screen.queryByRole('dialog', { name: 'Delete list' })).not.toBeInTheDocument();
    expect(screen.queryByText(DELETE_CONFLICT)).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Open' })).not.toBeInTheDocument();
    expect(router.state.location.pathname).toBe(`/lists/${workList.id}`);
    expect(api.callsTo(`DELETE /task-lists/${workList.id}`)).toHaveLength(1);
  });
});

describe('QuickAdd on a list', () => {
  it('QuickAdd_TitleAndEnter_CreatesTaskInThisListWithoutDueDateInServerOrder', async () => {
    const api = stubTaskApi([workTask({ title: 'Dated', dueDate: '2026-12-01' })]);
    const { user, queryClient } = await renderList();
    await screen.findByRole('button', { name: 'Dated' });
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries');
    const input = screen.getByLabelText('Add a task to Work');

    await user.type(input, '  Call mum  {Enter}');

    expect(await screen.findByRole('button', { name: 'Call mum' })).toBeInTheDocument();
    expect(api.callsTo(`POST /task-lists/${workList.id}/tasks`)[0]?.body).toEqual({
      title: 'Call mum',
      dueDate: null,
      priority: 'medium',
    });
    const titles = main()
      .getAllByRole('listitem')
      .map((row) => within(row).getByRole('button').textContent);
    expect(titles).toEqual(['Dated', 'Call mum']);
    expect(input).toHaveValue('');
    expect(input).toHaveFocus();
    expect(screen.getByText('Added "Call mum" to Work.')).toBeInTheDocument();
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.tasks.all });
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.lists.all });
  });

  it('QuickAdd_ListDeletedElsewhere_ShowsToastAndNotFound', async () => {
    const api = stubTaskApi([]);
    const { user } = await renderList();
    await screen.findByText(EMPTY);
    api.routes[`POST /task-lists/${workList.id}/tasks`] = () => problem(404);
    api.routes[`GET /task-lists/${workList.id}`] = () => problem(404);

    await user.type(screen.getByLabelText('Add a task to Work'), 'Late{Enter}');

    expect(await screen.findByText('This list no longer exists.')).toBeInTheDocument();
    const heading = await screen.findByRole('heading', { level: 1, name: NOT_FOUND });
    // Quick add (which had focus) is gone with the list: focus moves to the heading, not <body>.
    await waitFor(() => expect(heading).toHaveFocus());
  });
});

describe('Completed section', () => {
  it('Completed_Collapsed_ShowsExactCountBeforeExpandingAndRequestsCompletedOnlyOnFirstExpand', async () => {
    const api = stubTaskApi([
      workTask({ title: 'Open' }),
      workTask({ title: 'Done A', isCompleted: true, completedAt: '2026-11-27T10:00:00Z' }),
      workTask({ title: 'Done B', isCompleted: true, completedAt: '2026-11-28T10:00:00Z' }),
    ]);
    const { user } = await renderList();
    await screen.findByRole('button', { name: 'Open' });
    const completedPath = api.listTasksPath(workList.id, 'completed');

    // The list's `completedTaskCount` (SPEC 6.3): known without loading the completed tasks.
    expect(openSection()).toHaveAccessibleName('Completed (2)');
    expect(openSection()).toHaveAttribute('aria-expanded', 'false');
    expect(screen.queryByRole('button', { name: 'Done A' })).not.toBeInTheDocument();
    expect(api.callsTo(completedPath)).toHaveLength(0);

    await user.click(openSection());

    expect(openSection()).toHaveAttribute('aria-expanded', 'true');
    expect(await screen.findByRole('checkbox', { name: 'Done A' })).toBeChecked();
    // Most recently completed first (SPEC 5.4).
    const region = screen.getByRole('region', { name: 'Completed (2)' });
    const titles = within(region)
      .getAllByRole('listitem')
      .map((row) => within(row).getByRole('button').textContent);
    expect(titles).toEqual(['Done B', 'Done A']);
    expect(openSection()).toHaveAccessibleName('Completed (2)');

    // Collapsing and expanding again doesn't request it again.
    await user.click(openSection());
    expect(screen.queryByRole('checkbox', { name: 'Done A' })).not.toBeInTheDocument();
    expect(openSection()).toHaveAccessibleName('Completed (2)');
    await user.click(openSection());
    await screen.findByRole('checkbox', { name: 'Done A' });
    expect(api.callsTo(completedPath)).toHaveLength(1);
  });

  it('Completed_Truncated_ShowsExactCountAndFirst500Note', async () => {
    const api = stubTaskApi([], {
      lists: [inbox, { ...workList, completedTaskCount: 1234 }],
      counts: 'asGiven',
    });
    const done = workTask({ title: 'Done', isCompleted: true, completedAt: NOW.toISOString() });
    api.routes[api.listTasksPath(workList.id, 'completed')] = () =>
      json({ items: [done], truncated: true });
    const { user } = await renderList();
    expect(openSection()).toHaveAccessibleName('Completed (1234)');

    await user.click(openSection());

    expect(await screen.findByRole('checkbox', { name: 'Done' })).toBeChecked();
    expect(screen.getByText('Showing the 500 most recently completed tasks.')).toBeInTheDocument();
    expect(openSection()).toHaveAccessibleName('Completed (1234)');
  });

  it('Completed_NoneInList_ShowsZeroBeforeExpandingAndMessage', async () => {
    const api = stubTaskApi([]);
    const { user } = await renderList();

    expect(openSection()).toHaveAccessibleName('Completed (0)');
    expect(openSection()).toHaveAttribute('aria-expanded', 'false');
    expect(api.callsTo(api.listTasksPath(workList.id, 'completed'))).toHaveLength(0);

    await user.click(openSection());

    expect(await screen.findByText('No completed tasks in this list.')).toBeInTheDocument();
    expect(openSection()).toHaveAccessibleName('Completed (0)');
  });

  it('Completed_Unchecked_UncompletesAndTaskReturnsToOpenTasks', async () => {
    const done = workTask({ title: 'Done', isCompleted: true, completedAt: NOW.toISOString() });
    const api = stubTaskApi([done]);
    const { user } = await renderList();
    await screen.findByText(EMPTY);
    expect(openSection()).toHaveAccessibleName('Completed (1)');
    await user.click(openSection());

    await user.click(await screen.findByRole('checkbox', { name: 'Done' }));

    await waitFor(() => expect(api.callsTo(`POST /tasks/${done.id}/uncomplete`)).toHaveLength(1));
    expect(await screen.findByRole('checkbox', { name: 'Done' })).not.toBeChecked();
    expect(screen.queryByText(EMPTY)).not.toBeInTheDocument();
    await waitFor(() => expect(openSection()).toHaveAccessibleName('Completed (0)'));
  });

  it('Completed_TaskCompletedWhileCollapsed_CountGrowsByOneAfterListRefetch', async () => {
    const task = workTask({ title: 'Buy milk' });
    const api = stubTaskApi([
      task,
      workTask({ title: 'Done', isCompleted: true, completedAt: NOW.toISOString() }),
    ]);
    const { user } = await renderList();
    expect(openSection()).toHaveAccessibleName('Completed (1)');
    const listCalls = api.callsTo(`GET /task-lists/${workList.id}`).length;

    await user.click(await screen.findByRole('checkbox', { name: 'Buy milk' }));

    await waitFor(() => expect(openSection()).toHaveAccessibleName('Completed (2)'));
    expect(api.callsTo(`GET /task-lists/${workList.id}`).length).toBeGreaterThan(listCalls);
    expect(openSection()).toHaveAttribute('aria-expanded', 'false');
    // Still collapsed: the count needed no completed tasks.
    expect(api.callsTo(api.listTasksPath(workList.id, 'completed'))).toHaveLength(0);
  });

  it('Completed_CompletedTaskMovedToAnotherList_CountDrops', async () => {
    const done = workTask({ title: 'Done', isCompleted: true, completedAt: NOW.toISOString() });
    stubTaskApi([
      done,
      workTask({ title: 'Also done', isCompleted: true, completedAt: NOW.toISOString() }),
    ]);
    const { user } = await renderList();
    expect(openSection()).toHaveAccessibleName('Completed (2)');
    await user.click(openSection());

    await user.click(await screen.findByRole('button', { name: 'Done' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit task' });
    await user.selectOptions(within(dialog).getByLabelText('List'), 'Inbox');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(openSection()).toHaveAccessibleName('Completed (1)'));
    expect(screen.queryByRole('button', { name: 'Done' })).not.toBeInTheDocument();
  });

  it('Completed_CompletedTaskDeleted_CountDrops', async () => {
    const done = workTask({ title: 'Done', isCompleted: true, completedAt: NOW.toISOString() });
    stubTaskApi([done]);
    const { user } = await renderList();
    expect(openSection()).toHaveAccessibleName('Completed (1)');
    await user.click(openSection());

    await user.click(await screen.findByRole('button', { name: 'Done' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit task' });
    await user.click(within(dialog).getByRole('button', { name: 'Delete' }));
    const confirm = screen.getByRole('dialog', { name: 'Delete this task?' });
    await user.click(within(confirm).getByRole('button', { name: 'Delete' }));

    expect(await screen.findByText('Task deleted.')).toBeInTheDocument();
    await waitFor(() => expect(openSection()).toHaveAccessibleName('Completed (0)'));
  });
});

describe('Complete on a list', () => {
  it('Complete_Checked_LeavesOpenTasksAtOnceAndJoinsLoadedCompleted', async () => {
    const task = workTask({ title: 'Buy milk' });
    const api = stubTaskApi([task, workTask({ title: 'Walk dog' })]);
    const { user } = await renderList();
    await user.click(openSection());
    await screen.findByText('No completed tasks in this list.');
    expect(openSection()).toHaveAccessibleName('Completed (0)');
    const release = holdRoute(api, `POST /tasks/${task.id}/complete`);

    await user.click(screen.getByRole('checkbox', { name: 'Buy milk' }));

    // Before the server answered: optimistic rows; the count is the server's and follows the refetch.
    expect(screen.getByRole('checkbox', { name: 'Buy milk' })).toBeChecked();
    const region = screen.getByRole('region', { name: /^Completed/ });
    expect(within(region).getByRole('button', { name: 'Buy milk' })).toBeInTheDocument();
    expect(screen.getByText('Task completed.')).toBeInTheDocument();
    expect(screen.getByRole('checkbox', { name: 'Walk dog' })).toHaveFocus();

    await act(async () => release());
    await waitFor(() =>
      expect(api.callsTo(api.listTasksPath(workList.id, 'open')).length).toBeGreaterThan(1),
    );
    await waitFor(() => expect(openSection()).toHaveAccessibleName('Completed (1)'));
    expect(screen.getByRole('checkbox', { name: 'Buy milk' })).toBeChecked();
  });

  it('Complete_Undo_RestoresTheTaskToOpenTasks', async () => {
    const task = workTask({ title: 'Buy milk' });
    const api = stubTaskApi([task]);
    const { user } = await renderList();

    await user.click(await screen.findByRole('checkbox', { name: 'Buy milk' }));
    await waitFor(() => expect(api.tasks[0]?.isCompleted).toBe(true));
    expect(screen.queryByRole('button', { name: 'Buy milk' })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Undo' }));

    expect(await screen.findByRole('checkbox', { name: 'Buy milk' })).not.toBeChecked();
    await waitFor(() => expect(api.callsTo(`POST /tasks/${task.id}/uncomplete`)).toHaveLength(1));
    expect(api.tasks[0]?.isCompleted).toBe(false);
  });

  it('Complete_RequestFails_RollsBackAndShowsErrorToast', async () => {
    const task = workTask({ title: 'Buy milk' });
    stubTaskApi([task], { extra: { [`POST /tasks/${task.id}/complete`]: () => problem(500) } });
    const { user, queryClient } = await renderList();

    await user.click(await screen.findByRole('checkbox', { name: 'Buy milk' }));

    expect(
      await screen.findByText("Couldn't complete the task. Please try again."),
    ).toBeInTheDocument();
    expect(screen.getByRole('checkbox', { name: 'Buy milk' })).not.toBeChecked();
    expect(screen.queryByText('Task completed.')).not.toBeInTheDocument();
    const cached = queryClient.getQueryData<{ items: TaskDto[] }>(
      queryKeys.tasks.list(workList.id, 'open'),
    );
    expect(cached?.items.map((t) => t.id)).toEqual([task.id]);
  });
});

describe('Offline and task dialog on a list', () => {
  it('ListPage_Offline_DisablesMutatingControlsWithReason', async () => {
    stubTaskApi([workTask({ title: 'Buy milk' })]);
    const { user } = await renderList();
    await screen.findByRole('button', { name: 'Buy milk' });

    act(goOffline);

    const taskControls = [
      screen.getByRole('checkbox', { name: 'Buy milk' }),
      screen.getByRole('button', { name: 'Buy milk' }),
      screen.getByLabelText('Add a task to Work'),
      screen.getByRole('button', { name: 'Add' }),
      screen.getByRole('button', { name: 'Add task' }),
    ];
    for (const control of taskControls) {
      expect(control).toBeDisabled();
      expect(control).toHaveAccessibleDescription(OFFLINE_TASKS);
    }
    const menu = screen.getByRole('button', { name: 'List actions' });
    expect(menu).toBeDisabled();
    expect(menu).toHaveAccessibleDescription(OFFLINE_LISTS);
    // Reading stays possible: the completed section still opens.
    await user.click(openSection());
    expect(openSection()).toHaveAttribute('aria-expanded', 'true');
  });

  it('TaskDialog_AddTask_DefaultsToThisListWithoutDueDate', async () => {
    const api = stubTaskApi([]);
    const { user } = await renderList();
    await screen.findByText(EMPTY);

    await user.click(screen.getByRole('button', { name: 'Add task' }));
    const dialog = await screen.findByRole('dialog', { name: 'New task' });
    await waitFor(() => expect(within(dialog).getByLabelText('List')).toHaveValue(workList.id));
    expect(within(dialog).getByLabelText('Due date')).toHaveValue('');
    await user.type(within(dialog).getByLabelText('Title'), 'From dialog');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(await screen.findByRole('button', { name: 'From dialog' })).toBeInTheDocument();
    expect(api.callsTo(`POST /task-lists/${workList.id}/tasks`)).toHaveLength(1);
  });

  it.each([
    ['Create', 'Add task', 'New task'],
    ['Save', 'Buy milk', 'Edit task'],
  ])(
    'TaskDialog_%s404ListDeletedElsewhere_KeepsDialogAndTextThenShowsNotFound',
    async (action, opener, dialogName) => {
      const task = workTask({ title: 'Buy milk' });
      const write =
        action === 'Create' ? `POST /task-lists/${workList.id}/tasks` : `PUT /tasks/${task.id}`;
      const lists = [inbox, workList];
      const api = stubTaskApi([task], { lists });
      const { user } = await renderList();
      await screen.findByRole('button', { name: 'Buy milk' });
      await user.click(screen.getByRole('button', { name: opener }));
      const dialog = await screen.findByRole('dialog', { name: dialogName });
      await waitFor(() => expect(within(dialog).getByLabelText('List')).toHaveValue(workList.id));
      const title = within(dialog).getByLabelText('Title');
      await user.clear(title);
      await user.type(title, 'Typed');
      lists.pop(); // deleted with its tasks on another device
      for (const key of [
        write,
        `GET /task-lists/${workList.id}`,
        api.listTasksPath(workList.id, 'open'),
      ]) {
        api.routes[key] = () => problem(404);
      }

      await user.keyboard('{Enter}');

      const heading = await screen.findByRole('heading', { level: 1, name: NOT_FOUND });
      // The page behind it changed, the dialog didn't: same element, still open, message and text kept.
      expect(screen.getByRole('dialog', { name: dialogName })).toBe(dialog);
      expect(within(dialog).getByRole('alert')).toHaveTextContent(
        'This task or its list no longer exists. Close the dialog to see the current tasks.',
      );
      expect(title).toHaveValue('Typed');
      expect(title).toHaveFocus();
      await waitFor(() =>
        expect(within(dialog).getByLabelText('List')).toHaveDisplayValue('Unavailable'),
      );

      // Saving again without choosing a list: message at the field, nothing sent, text kept.
      await user.keyboard('{Enter}');

      const select = within(dialog).getByLabelText('List');
      expect(select).toHaveAttribute('aria-invalid', 'true');
      expect(select).toHaveAccessibleDescription('Choose another list.');
      expect(select).toHaveFocus();
      expect(title).toHaveValue('Typed');

      await user.keyboard('{Escape}');

      expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
      expect(heading).toHaveFocus();
      expect(api.callsTo(write)).toHaveLength(1);
    },
  );

  it('TaskDialog_CreateListGoneThenInboxChosen_CreatesTaskInInbox', async () => {
    const lists = [inbox, workList];
    const api = stubTaskApi([], { lists });
    const { user, queryClient } = await renderList();
    await user.click(screen.getByRole('button', { name: 'Add task' }));
    const dialog = await screen.findByRole('dialog', { name: 'New task' });
    const select = within(dialog).getByLabelText('List');
    await waitFor(() => expect(select).toHaveValue(workList.id));
    lists.pop(); // deleted on another device
    await act(() => queryClient.refetchQueries({ queryKey: queryKeys.lists.all, exact: true }));
    await user.type(within(dialog).getByLabelText('Title'), 'Typed{Enter}');
    expect(select).toHaveAccessibleDescription('Choose another list.');
    expect(select).toHaveFocus();

    await user.selectOptions(select, inbox.id);
    expect(select).not.toHaveAttribute('aria-invalid');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(api.callsTo(`POST /task-lists/${inbox.id}/tasks`)).toHaveLength(1);
    expect(api.callsTo(`POST /task-lists/${workList.id}/tasks`)).toHaveLength(0);
  });

  it('TaskDialog_RowClicked_OpensEditForThatTask', async () => {
    stubTaskApi([workTask({ title: 'Buy milk', notes: 'Oat' })]);
    const { user } = await renderList();

    await user.click(await screen.findByRole('button', { name: 'Buy milk' }));

    const dialog = await screen.findByRole('dialog', { name: 'Edit task' });
    expect(within(dialog).getByLabelText('Title')).toHaveValue('Buy milk');
    expect(within(dialog).getByLabelText('Notes')).toHaveValue('Oat');
  });
});
