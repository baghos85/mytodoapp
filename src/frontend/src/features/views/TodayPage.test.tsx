import { act, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { queryKeys } from '../../shared/api/queryKeys';
import { formatDateOnly } from '../../shared/lib/dates';
import { problem, stubCaches } from '../../test/fetchStub';
import { renderApp, renderRoute } from '../../test/renderWithProviders';
import { pressLikeSafari } from '../../test/safari';
import {
  fixClock,
  inbox,
  makeTask,
  NOW,
  stubTaskApi,
  TIME_ZONE,
  TODAY,
  workList,
} from '../../test/taskApi';

const EMPTY = 'Nothing due today. Enjoy your day!';

async function renderToday() {
  const result = renderRoute('/today');
  await screen.findByRole('heading', { level: 1, name: 'Today' });
  return result;
}

function section(name: string) {
  return screen.getByRole('region', { name });
}

function goOffline() {
  vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false);
  window.dispatchEvent(new Event('offline'));
}

// Lazy route modules this file navigates to: loaded up front, so a cold transform under a busy full run
// cannot exceed a wait (see docs/LEARNINGS.md, router.test.tsx).
beforeAll(async () => {
  await Promise.all([import('./TodayPage'), import('../auth/LoginPage')]);
}, 30_000);

beforeEach(() => {
  fixClock();
});

afterEach(() => {
  vi.useRealTimers();
});

describe('TodayPage', () => {
  it('TodayPage_Loading_ShowsHeadingAtOnceAndSkeletonRows', async () => {
    const api = stubTaskApi([]);
    api.routes[api.todayPath] = () => new Promise<Response>(() => undefined);

    await renderToday();

    expect(await screen.findByText('Loading tasks…')).toBeInTheDocument();
  });

  it('TodayPage_NoTasks_ShowsEmptyStateAndSendsBrowserTimeZone', async () => {
    const api = stubTaskApi([]);
    await renderToday();

    expect(await screen.findByText(EMPTY)).toBeInTheDocument();
    expect(api.callsTo(`GET /tasks/today?timeZone=${encodeURIComponent(TIME_ZONE)}`)).toHaveLength(
      1,
    );
    expect(screen.queryByRole('region', { name: 'Overdue' })).not.toBeInTheDocument();
  });

  it('TodayPage_OverdueAndTodayTasks_ShowsOverdueSectionFirstWithLabelAndDate', async () => {
    const overdue = makeTask({ title: 'Pay rent', dueDate: '2026-11-25', priority: 'high' });
    const dueToday = makeTask({ title: 'Buy milk', listId: workList.id, listName: 'Work' });
    stubTaskApi([dueToday, overdue]);
    await renderToday();

    const overdueSection = await screen.findByRole('region', { name: 'Overdue' });
    const todaySection = section('Today');
    expect(
      overdueSection.compareDocumentPosition(todaySection) & Node.DOCUMENT_POSITION_FOLLOWING,
    ).toBeTruthy();

    const overdueRow = within(overdueSection).getByRole('listitem');
    expect(within(overdueRow).getByRole('checkbox', { name: 'Pay rent' })).not.toBeChecked();
    expect(overdueRow).toHaveTextContent(`Overdue · ${formatDateOnly('2026-11-25')}`);
    expect(overdueRow).toHaveTextContent('Priority: High');
    expect(overdueRow).toHaveTextContent('List: Inbox');

    const todayRow = within(todaySection).getByRole('listitem');
    expect(within(todayRow).getByRole('button', { name: 'Buy milk' })).toBeInTheDocument();
    expect(todayRow).toHaveTextContent('Priority: Medium');
    expect(todayRow).toHaveTextContent('List: Work');
    expect(todayRow).not.toHaveTextContent('Overdue');
  });

  it('TodayPage_OnlyOverdueTasks_ShowsEmptyTodaySection', async () => {
    stubTaskApi([makeTask({ title: 'Pay rent', dueDate: '2026-11-27' })]);
    await renderToday();

    await screen.findByRole('region', { name: 'Overdue' });
    expect(within(section('Today')).getByText(EMPTY)).toBeInTheDocument();
  });

  it('TaskRow_NotesWithMarkup_RendersPlainText', async () => {
    stubTaskApi([makeTask({ title: 'Read', notes: '<b>not bold</b>\nsecond line' })]);
    await renderToday();

    const row = within(await screen.findByRole('region', { name: 'Today' })).getByRole('listitem');
    expect(row).toHaveTextContent('<b>not bold</b>');
    expect(row.querySelector('b')).toBeNull();
  });

  it('TodayPage_LoadFails_ShowsErrorAndRetryLoadsAgain', async () => {
    const api = stubTaskApi([makeTask({ title: 'Buy milk' })]);
    const working = api.routes[api.todayPath];
    api.routes[api.todayPath] = () => problem(500);
    const { user } = await renderToday();

    expect(await screen.findByRole('alert')).toHaveTextContent("Couldn't load tasks.");
    if (working) api.routes[api.todayPath] = working;
    await user.click(screen.getByRole('button', { name: 'Retry' }));

    expect(await screen.findByRole('button', { name: 'Buy milk' })).toBeInTheDocument();
    expect(api.callsTo(api.todayPath)).toHaveLength(2);
  });

  it('TodayPage_LocalMidnightPasses_RefetchesForTheNewDay', async () => {
    let serverToday = TODAY;
    const api = stubTaskApi([makeTask({ title: 'Due tomorrow', dueDate: '2026-11-29' })], {
      today: () => serverToday,
    });
    const { queryClient } = await renderToday();
    await screen.findByText(EMPTY);

    // 00:00:01 on 29 Nov in Los Angeles; the user comes back to the app.
    serverToday = '2026-11-29';
    vi.setSystemTime(new Date('2026-11-29T08:00:01Z'));
    act(() => {
      window.dispatchEvent(new Event('focus'));
    });

    expect(await screen.findByRole('button', { name: 'Due tomorrow' })).toBeInTheDocument();
    expect(api.callsTo(api.todayPath)).toHaveLength(2);
    expect(queryClient.getQueryData(queryKeys.tasks.today(TIME_ZONE, '2026-11-29'))).toBeDefined();
  });

  it('TodayPage_Offline_ShowsBannerAndDisablesEveryMutatingControlWithReason', async () => {
    stubTaskApi([makeTask({ title: 'Buy milk' })]);
    await renderToday();
    await screen.findByRole('button', { name: 'Buy milk' });

    act(goOffline);

    expect(
      screen.getByText("You're offline. Showing saved data; changes are disabled."),
    ).toBeInTheDocument();
    const reason = "You're offline. You need a connection to change tasks.";
    const controls = [
      screen.getByRole('checkbox', { name: 'Buy milk' }),
      screen.getByRole('button', { name: 'Buy milk' }),
      screen.getByLabelText('Add a task for today'),
      screen.getByRole('button', { name: 'Add' }),
    ];
    for (const control of controls) {
      expect(control).toBeDisabled();
      expect(control).toHaveAccessibleDescription(reason);
    }
  });

  it('TodayPage_OfflineWithNothingSaved_ShowsNotAvailableOffline', async () => {
    const api = stubTaskApi([]);
    api.routes[api.todayPath] = () => Promise.reject(new TypeError('Failed to fetch'));
    vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false);

    await renderToday();

    expect(await screen.findByText("This page isn't available offline.")).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Retry' })).not.toBeInTheDocument();
  });

  it('TodayPage_401_ClearsCachedTaskQueriesAndGoesToSignIn', async () => {
    const caches = stubCaches();
    const api = stubTaskApi([]);
    api.routes[api.todayPath] = () => problem(401);
    const { router, queryClient } = renderApp('/today');
    // No wait for the Today heading: the redirect may replace it before a query would see it.

    expect(await screen.findByRole('heading', { level: 1, name: 'Sign in' })).toBeInTheDocument();
    expect(router.state.location.search).toBe('?returnUrl=%2Ftoday');
    // The 401 came from the task query, and the page didn't keep refetching (and getting 401) while
    // the sign-in page loaded. One extra request can race the redirect.
    const calls = api.callsTo(api.todayPath).length;
    expect(calls).toBeGreaterThanOrEqual(1);
    expect(calls).toBeLessThanOrEqual(2);
    await waitFor(() => expect(caches.delete).toHaveBeenCalledWith('api-v1'));
    const taskQueries = queryClient.getQueryCache().findAll({ queryKey: queryKeys.tasks.all });
    expect(taskQueries).toHaveLength(0);
  });
});

describe('QuickAdd on Today', () => {
  it('QuickAdd_TitleAndEnter_CreatesTaskInInboxDueTodayAndShowsIt', async () => {
    const api = stubTaskApi([]);
    const { user } = await renderToday();
    await screen.findByText(EMPTY);
    const input = screen.getByLabelText('Add a task for today');

    await user.type(input, '  Call mum  {Enter}');

    expect(await screen.findByRole('button', { name: 'Call mum' })).toBeInTheDocument();
    expect(api.callsTo(`POST /task-lists/${inbox.id}/tasks`)[0]?.body).toEqual({
      title: 'Call mum',
      dueDate: TODAY,
      priority: 'medium',
    });
    expect(input).toHaveValue('');
    expect(input).toHaveFocus();
    expect(screen.getByText('Added "Call mum" to the Inbox.')).toBeInTheDocument();
  });

  it('QuickAdd_EmptyTitle_ShowsErrorWithoutRequest', async () => {
    const api = stubTaskApi([]);
    const { user } = await renderToday();

    await user.type(screen.getByLabelText('Add a task for today'), '   {Enter}');

    expect(await screen.findByRole('alert')).toHaveTextContent('Enter a title.');
    expect(api.callsTo(`POST /task-lists/${inbox.id}/tasks`)).toHaveLength(0);
  });

  it('QuickAdd_Server400_ShowsMessageAtTheField', async () => {
    stubTaskApi([], {
      extra: {
        [`POST /task-lists/${inbox.id}/tasks`]: () =>
          problem(400, { errors: { title: ['The title must be between 1 and 200 characters.'] } }),
      },
    });
    const { user } = await renderToday();
    const input = screen.getByLabelText('Add a task for today');

    await user.type(input, 'x{Enter}');

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'The title must be between 1 and 200 characters.',
    );
    expect(input).toHaveAttribute('aria-invalid', 'true');
    expect(input).toHaveValue('x');
  });

  it('QuickAdd_Server404_ShowsListGoneToastWithoutDialogWording', async () => {
    const api = stubTaskApi([], {
      extra: { [`POST /task-lists/${inbox.id}/tasks`]: () => problem(404) },
    });
    const { user } = await renderToday();
    await screen.findByText(EMPTY);
    const input = screen.getByLabelText('Add a task for today');

    await user.type(input, 'Call mum{Enter}');

    expect(
      await screen.findByText("Couldn't add the task. Its list no longer exists."),
    ).toBeInTheDocument();
    expect(screen.queryByText(/dialog/i)).not.toBeInTheDocument();
    expect(input).toHaveValue('Call mum');
    // What the page shows is out of date: refetched, without adding the task again.
    await waitFor(() => expect(api.callsTo(api.todayPath)).toHaveLength(2));
    expect(input).toHaveFocus();
    expect(api.callsTo(`POST /task-lists/${inbox.id}/tasks`)).toHaveLength(1);
  });

  it('QuickAdd_Success_InvalidatesTaskViewsAndListCounts', async () => {
    stubTaskApi([]);
    const { user, queryClient } = await renderToday();
    await screen.findByText(EMPTY);
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries');

    await user.type(screen.getByLabelText('Add a task for today'), 'Call mum{Enter}');

    await screen.findByRole('button', { name: 'Call mum' });
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.tasks.all });
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.lists.all });
  });
});

describe('Complete on Today', () => {
  it('Complete_Checked_RowLeavesAtOnceAndUndoToastIsShown', async () => {
    const task = makeTask({ title: 'Buy milk' });
    const other = makeTask({ title: 'Walk dog' });
    const api = stubTaskApi([task, other]);
    const completeKey = `POST /tasks/${task.id}/complete`;
    const complete = api.routes[completeKey];
    let finish: () => Promise<void> = async () => undefined;
    // The server answers only when the test says so.
    api.routes[completeKey] = (request) =>
      new Promise<Response>((resolve) => {
        finish = async () => {
          if (complete) resolve(await complete(request));
        };
      });
    const { user } = await renderToday();

    await user.click(await screen.findByRole('checkbox', { name: 'Buy milk' }));

    // Before the server answered: optimistic.
    await waitFor(() =>
      expect(screen.queryByRole('button', { name: 'Buy milk' })).not.toBeInTheDocument(),
    );
    expect(api.callsTo(`POST /tasks/${task.id}/complete`)).toHaveLength(1);
    expect(screen.getByText('Task completed.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Undo' })).toBeInTheDocument();
    // Focus moved on to the next task instead of being lost with the removed row.
    expect(screen.getByRole('checkbox', { name: 'Walk dog' })).toHaveFocus();

    await act(async () => finish());
    await waitFor(() => expect(api.callsTo(api.todayPath)).toHaveLength(2));
    expect(screen.queryByRole('button', { name: 'Buy milk' })).not.toBeInTheDocument();
  });

  it('Complete_Undo_CallsUncompleteAndRowComesBack', async () => {
    const task = makeTask({ title: 'Buy milk' });
    const api = stubTaskApi([task]);
    const { user } = await renderToday();

    await user.click(await screen.findByRole('checkbox', { name: 'Buy milk' }));
    await waitFor(() => expect(api.tasks[0]?.isCompleted).toBe(true));
    await user.click(screen.getByRole('button', { name: 'Undo' }));

    expect(await screen.findByRole('checkbox', { name: 'Buy milk' })).not.toBeChecked();
    await waitFor(() => expect(api.callsTo(`POST /tasks/${task.id}/uncomplete`)).toHaveLength(1));
    expect(api.tasks[0]?.isCompleted).toBe(false);
    expect(screen.queryByText('Task completed.')).not.toBeInTheDocument();
  });

  it('Complete_RequestFails_RollsBackAndShowsErrorToast', async () => {
    const task = makeTask({ title: 'Buy milk' });
    stubTaskApi([task], {
      extra: { [`POST /tasks/${task.id}/complete`]: () => problem(500) },
    });
    const { user } = await renderToday();

    await user.click(await screen.findByRole('checkbox', { name: 'Buy milk' }));

    expect(
      await screen.findByText("Couldn't complete the task. Please try again."),
    ).toBeInTheDocument();
    expect(screen.getByRole('checkbox', { name: 'Buy milk' })).not.toBeChecked();
    expect(screen.queryByText('Task completed.')).not.toBeInTheDocument();
  });

  it('Complete_Settled_InvalidatesTaskViewsAndListCounts', async () => {
    const task = makeTask({ title: 'Buy milk' });
    const api = stubTaskApi([task]);
    const { user, queryClient } = await renderToday();
    await screen.findByRole('checkbox', { name: 'Buy milk' });
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries');

    await user.click(screen.getByRole('checkbox', { name: 'Buy milk' }));

    await waitFor(() => expect(api.callsTo(api.todayPath)).toHaveLength(2));
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.tasks.all });
    expect(invalidate).toHaveBeenCalledWith({ queryKey: queryKeys.lists.all });
  });
});

describe('Today with fixed time', () => {
  it('FixedClock_IsLateEveningInLosAngelesButNextDayInUtc', () => {
    // Guards the premise of these tests: the view must use the browser zone, not UTC.
    expect(NOW.toISOString().slice(0, 10)).toBe('2026-11-29');
    expect(new Intl.DateTimeFormat('en-CA', { timeZone: TIME_ZONE }).format(NOW)).toBe(TODAY);
  });

  it('TodayPage_TaskDueTodayInBrowserZone_ShowsInTodayNotOverdue', async () => {
    // In UTC it is already 29 Nov, so a UTC-based "today" would mark this task overdue.
    stubTaskApi([makeTask({ title: 'Due today', dueDate: TODAY })]);
    await renderToday();

    const todaySection = await screen.findByRole('region', { name: 'Today' });
    expect(within(todaySection).getByRole('button', { name: 'Due today' })).toBeInTheDocument();
    expect(screen.queryByRole('region', { name: 'Overdue' })).not.toBeInTheDocument();
  });
});

describe('TaskDialog in Safari', () => {
  it('TaskDialog_Cancelled_ReturnsFocusToTask', async () => {
    pressLikeSafari();
    stubTaskApi([makeTask({ title: 'Buy milk' })]);
    const { user } = await renderToday();
    const opener = await screen.findByRole('button', { name: 'Buy milk' });

    await user.click(opener);
    await user.click(screen.getByRole('button', { name: 'Cancel' }));

    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(opener).toHaveFocus();
  });

  it('TaskDialog_TaskDeleted_MovesFocusToHeading', async () => {
    pressLikeSafari();
    stubTaskApi([makeTask({ title: 'Buy milk' })]);
    const { user } = await renderToday();
    await user.click(await screen.findByRole('button', { name: 'Buy milk' }));
    await user.click(screen.getByRole('button', { name: 'Delete' }));

    await user.click(
      within(screen.getByRole('dialog', { name: 'Delete this task?' })).getByRole('button', {
        name: 'Delete',
      }),
    );

    await waitFor(() =>
      expect(screen.getByRole('heading', { level: 1, name: 'Today' })).toHaveFocus(),
    );
  });
});
