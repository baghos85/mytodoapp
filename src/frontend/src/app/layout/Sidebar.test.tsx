import type { QueryClient } from '@tanstack/react-query';
import { act, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeAll, describe, expect, it, vi } from 'vitest';
import { queryKeys } from '../../shared/api/queryKeys';
import { meHandler, problem, stubCaches } from '../../test/fetchStub';
import { makeList, NEW_LIST_ID, stubListApi } from '../../test/listApi';
import { createTestQueryClient, renderApp, renderRoute } from '../../test/renderWithProviders';
import {
  fixClock,
  inbox,
  makeTask,
  stubTaskApi,
  TIME_ZONE,
  TODAY,
  workList,
} from '../../test/taskApi';
import { setViewportWidth, viewports } from '../../test/viewport';

const errands = makeList({
  id: '0193a1b2-0000-7000-8000-00000000a003',
  name: 'Errands',
  openTaskCount: 1,
});
const countedLists = [{ ...inbox, openTaskCount: 3 }, errands, { ...workList, openTaskCount: 0 }];

/** The persistent desktop sidebar. */
function sidebar() {
  // The `<aside>` has no accessible name, so Testing Library doesn't expose it as `complementary`.
  const aside = screen.getByRole('navigation', { name: 'Main' }).closest('aside');
  if (!aside) throw new Error('No desktop sidebar');
  return within(aside);
}
const listsSection = (scope = sidebar()) =>
  within(scope.getByRole('navigation', { name: 'Lists' }));
const todayLink = (scope = sidebar()) =>
  within(scope.getByRole('navigation', { name: 'Main' })).getByRole('link', { name: /^Today/ });

/** The signed-in layout replaced the loading one: navigation (desktop, mobile) or the menu button (tablet). */
async function shellShown() {
  await waitFor(() =>
    expect(
      screen.queryByRole('navigation', { name: 'Main' }) ??
        screen.queryByRole('button', { name: 'Open navigation' }),
    ).not.toBeNull(),
  );
}

/** The real route table at `path`, once the signed-in layout is shown. */
async function renderShell(path: string, queryClient?: QueryClient) {
  const result = renderRoute(path, queryClient);
  await shellShown();
  return result;
}

/** Like `renderShell`, with the app's own query client (global `401` handling). */
async function renderAppShell(path: string) {
  const result = renderApp(path);
  await shellShown();
  return result;
}

function goOffline() {
  vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false);
  window.dispatchEvent(new Event('offline'));
}

// Lazy route modules this file navigates to, loaded up front (docs/LEARNINGS.md).
beforeAll(async () => {
  await Promise.all([
    import('../../features/views/TodayPage'),
    import('../../features/views/UpcomingPage'),
    import('../../features/lists/ListPage'),
    import('../../features/account/AccountPage'),
    import('../../features/auth/LoginPage'),
  ]);
}, 30_000);

afterEach(() => {
  vi.useRealTimers();
  vi.restoreAllMocks();
});

describe('Sidebar Today count', () => {
  it('Sidebar_TodayCount_CountsOverdueAndDueTodayTasksWithAccessibleName', async () => {
    fixClock();
    stubTaskApi([
      makeTask({ title: 'Pay rent', dueDate: '2026-11-25' }),
      makeTask({ title: 'Buy milk' }),
      makeTask({ title: 'Later', dueDate: '2026-12-02' }),
      makeTask({ title: 'Someday', dueDate: null }),
    ]);
    await renderShell('/today');

    const link = await sidebar().findByRole('link', { name: 'Today, 2 open tasks' });
    expect(link).toHaveAttribute('href', '/today');
    expect(link).toHaveAttribute('aria-current', 'page');
    expect(within(link).getByText('2')).toBeInTheDocument();
    // No counts for Upcoming / Completed (SPEC 6.2).
    expect(sidebar().getByRole('link', { name: 'Upcoming' })).toBeInTheDocument();
    expect(sidebar().getByRole('link', { name: 'Completed' })).toBeInTheDocument();
  });

  it('Sidebar_NoTodayTasks_ShowsZero', async () => {
    fixClock();
    stubTaskApi([makeTask({ dueDate: '2026-12-02' })]);
    await renderShell('/upcoming');

    const link = await sidebar().findByRole('link', { name: 'Today, 0 open tasks' });
    expect(within(link).getByText('0')).toBeInTheDocument();
  });

  it('Sidebar_TodayResponseTruncated_Shows500Plus', async () => {
    fixClock();
    stubTaskApi([makeTask()], { truncated: true });
    await renderShell('/upcoming');

    const link = await sidebar().findByRole('link', { name: 'Today, more than 500 open tasks' });
    expect(within(link).getByText('500+')).toBeInTheDocument();
  });

  it('Sidebar_TodayRequestFails_ShowsTodayWithoutCount', async () => {
    fixClock();
    const api = stubTaskApi([makeTask()]);
    api.routes[api.todayPath] = () => problem(500);
    await renderShell('/upcoming');

    await waitFor(() => expect(api.callsTo(api.todayPath)).toHaveLength(1));
    expect(todayLink()).toHaveAccessibleName('Today');
  });

  it('Sidebar_OnTodayPage_SharesTheTodayRequestWithThePage', async () => {
    fixClock();
    const api = stubTaskApi([makeTask()]);
    const { user } = await renderShell('/today');
    await sidebar().findByRole('link', { name: 'Today, 1 open task' });

    await user.click(sidebar().getByRole('link', { name: 'Upcoming' }));
    await screen.findByRole('heading', { level: 1, name: 'Upcoming' });

    expect(api.callsTo(api.todayPath)).toHaveLength(1);
  });

  it('Sidebar_TodayQueryAlreadyCached_ShowsCountWithoutARequest', async () => {
    fixClock();
    const api = stubTaskApi([]);
    const queryClient = createTestQueryClient();
    // Production `staleTime` (SPEC 10.8): fresh cached data is not fetched again.
    queryClient.setQueryDefaults(queryKeys.tasks.all, { staleTime: 30_000 });
    queryClient.setQueryData(queryKeys.tasks.today(TIME_ZONE, TODAY), {
      items: [makeTask(), makeTask(), makeTask()],
      truncated: false,
    });

    await renderShell('/upcoming', queryClient);

    expect(await sidebar().findByRole('link', { name: 'Today, 3 open tasks' })).toBeInTheDocument();
    await screen.findByRole('heading', { level: 1, name: 'Upcoming' });
    expect(api.callsTo(api.todayPath)).toHaveLength(0);
  });

  it('Sidebar_TaskAddedAndCompletedOnToday_UpdatesCountWithoutReload', async () => {
    fixClock();
    stubTaskApi([makeTask({ title: 'Buy milk' })]);
    const { user } = await renderShell('/today');
    await sidebar().findByRole('link', { name: 'Today, 1 open task' });

    await user.type(
      screen.getByRole('textbox', { name: 'Add a task for today' }),
      'Call mum{Enter}',
    );
    expect(await sidebar().findByRole('link', { name: 'Today, 2 open tasks' })).toBeInTheDocument();

    await user.click(await screen.findByRole('checkbox', { name: 'Buy milk' }));
    expect(await sidebar().findByRole('link', { name: 'Today, 1 open task' })).toBeInTheDocument();
  });
});

describe('Sidebar Lists section', () => {
  it('Sidebar_Lists_ShowsInboxFirstWithCountsAndMarksTheCurrentList', async () => {
    stubListApi(countedLists);
    await renderShell(`/lists/${workList.id}`);

    const workLink = await listsSection().findByRole('link', { name: 'Work, 0 open tasks' });
    const links = listsSection().getAllByRole('link');
    const names = ['Inbox, 3 open tasks', 'Errands, 1 open task', 'Work, 0 open tasks'];
    expect(links).toHaveLength(names.length);
    links.forEach((link, index) => expect(link).toHaveAccessibleName(names[index]));
    expect(links[0]).toHaveAttribute('href', `/lists/${inbox.id}`);
    expect(workLink).toHaveAttribute('href', `/lists/${workList.id}`);
    expect(workLink).toHaveAttribute('aria-current', 'page');
    expect(links[0]).not.toHaveAttribute('aria-current');
    // Zero is shown as a number (SPEC 6.2 Counts).
    expect(within(workLink).getByText('0')).toBeInTheDocument();
    expect(listsSection().getByRole('heading', { level: 2, name: 'Lists' })).toBeInTheDocument();
    // The sidebar has no separate link to `/lists`; that is the mobile entry point.
    expect(sidebar().queryByRole('link', { name: 'Lists' })).not.toBeInTheDocument();
  });

  it('Sidebar_Keyboard_TabOrderFollowsTheVisualOrder', async () => {
    stubListApi(countedLists);
    const { user } = await renderShell('/account');
    await listsSection().findByRole('link', { name: 'Work, 0 open tasks' });
    sidebar().getByRole('link', { name: 'Completed' }).focus();

    const expected = [
      'Inbox, 3 open tasks',
      'Errands, 1 open task',
      'Work, 0 open tasks',
      'New list',
      'Account',
    ];
    for (const name of expected) {
      await user.tab();
      expect(document.activeElement).toHaveAccessibleName(name);
    }
  });

  it('Sidebar_Loading_ShowsSkeletonInTheSection', async () => {
    const api = stubListApi();
    api.routes['GET /task-lists'] = () => new Promise<Response>(() => undefined);
    await renderShell('/account');

    expect(await listsSection().findByText('Loading lists…')).toBeInTheDocument();
  });

  it('Sidebar_ListsLoadFails_ShowsErrorInTheSectionAndRetryLoadsThem', async () => {
    const api = stubListApi();
    const listsRoute = api.routes['GET /task-lists'];
    api.routes['GET /task-lists'] = () => problem(500);
    const { user } = await renderShell('/account');

    expect(await listsSection().findByText("Couldn't load lists.")).toBeInTheDocument();
    // The rest of the sidebar keeps working.
    expect(todayLink()).toBeInTheDocument();
    expect(sidebar().getByRole('region', { name: 'Account' })).toBeInTheDocument();
    expect(sidebar().getByRole('link', { name: 'Privacy' })).toBeInTheDocument();
    expect(listsSection().getByRole('button', { name: 'New list' })).toBeEnabled();

    if (listsRoute) api.routes['GET /task-lists'] = listsRoute;
    await user.click(listsSection().getByRole('button', { name: 'Retry' }));

    expect(
      await listsSection().findByRole('link', { name: 'Inbox, 0 open tasks' }),
    ).toBeInTheDocument();
    expect(listsSection().queryByText("Couldn't load lists.")).not.toBeInTheDocument();
  });

  it('Sidebar_NewList_CreatesTheListShowsItInTheSectionAndNavigatesToIt', async () => {
    const api = stubListApi();
    const { user, router } = await renderShell('/account');
    await listsSection().findByRole('link', { name: 'Inbox, 0 open tasks' });

    await user.click(listsSection().getByRole('button', { name: 'New list' }));
    const dialog = screen.getByRole('dialog', { name: 'New list' });
    await user.type(within(dialog).getByLabelText('Name'), 'Groceries');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(router.state.location.pathname).toBe(`/lists/${NEW_LIST_ID}`));
    const created = await listsSection().findByRole('link', { name: 'Groceries, 0 open tasks' });
    // The router state changes before React renders the new location.
    await waitFor(() => expect(created).toHaveAttribute('aria-current', 'page'));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(api.callsTo('POST /task-lists').map((r) => r.body)).toEqual([{ name: 'Groceries' }]);
  });

  it('Sidebar_ListRenamedOrDeleted_SectionFollowsTheListsQuery', async () => {
    const api = stubListApi(countedLists);
    const { queryClient } = await renderShell('/account');
    await listsSection().findByRole('link', { name: 'Work, 0 open tasks' });

    // What a rename / delete does (#38, #39): change the server, then invalidate `['lists']`.
    api.lists.splice(1, 1);
    api.lists[1] = { ...workList, name: 'Office' };
    await act(() => queryClient.invalidateQueries({ queryKey: queryKeys.lists.all }));

    await waitFor(() => {
      const links = listsSection().getAllByRole('link');
      expect(links).toHaveLength(2);
      expect(links[0]).toHaveAccessibleName('Inbox, 3 open tasks');
      expect(links[1]).toHaveAccessibleName('Office, 0 open tasks');
    });
  });

  it('Sidebar_Offline_DisablesNewListWithReasonAndKeepsCachedListsAndCounts', async () => {
    const api = stubListApi(countedLists);
    const { user } = await renderShell('/account');
    await listsSection().findByRole('link', { name: 'Inbox, 3 open tasks' });

    act(goOffline);

    const newList = listsSection().getByRole('button', { name: 'New list' });
    expect(newList).toBeDisabled();
    expect(newList).toHaveAccessibleDescription(
      "You're offline. You need a connection to change lists.",
    );
    expect(listsSection().getByRole('link', { name: 'Inbox, 3 open tasks' })).toBeInTheDocument();
    await user.click(newList);
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(api.callsTo('POST /task-lists')).toHaveLength(0);
  });

  it('Sidebar_SessionExpires_ListsAreClearedWithTheCache', async () => {
    const api = stubListApi(countedLists);
    stubCaches();
    const { queryClient } = await renderAppShell('/account');
    await listsSection().findByRole('link', { name: 'Errands, 1 open task' });

    // The session expires on the server: the next request gets `401` (SPEC 6.1).
    api.routes['GET /auth/me'] = meHandler(null);
    api.routes['GET /task-lists'] = () => problem(401);
    // The sidebar's lists refetch (e.g. after a mutation) and get the `401`.
    act(() => void queryClient.invalidateQueries({ queryKey: queryKeys.lists.all }));

    expect(await screen.findByRole('heading', { level: 1, name: 'Sign in' })).toBeInTheDocument();
    expect(queryClient.getQueryData(queryKeys.lists.all)).toBeUndefined();
    expect(screen.queryByRole('navigation', { name: 'Lists' })).not.toBeInTheDocument();
    expect(screen.queryByText('Errands')).not.toBeInTheDocument();
  });
});

describe('Sidebar account', () => {
  it('Sidebar_Account_ShowsTheFullEmailAsTextAndTooltip', async () => {
    stubListApi(countedLists);
    await renderShell('/today');

    // Clipped to one line by CSS (layout is checked in E2E); the full address stays readable.
    const account = within(sidebar().getByRole('region', { name: 'Account' }));
    const email = await account.findByText('ada@example.com');
    expect(email).toHaveAttribute('title', 'ada@example.com');
  });
});

describe('Sidebar breakpoints', () => {
  it('Sidebar_TabletDrawer_ShowsCountsAndListsAndClosesWhenAListIsFollowed', async () => {
    fixClock();
    setViewportWidth(viewports.tablet);
    stubTaskApi([makeTask()], { lists: countedLists, counts: 'asGiven' });
    const { user, router } = await renderShell('/upcoming');
    await screen.findByRole('heading', { level: 1, name: 'Upcoming' });

    await user.click(screen.getByRole('button', { name: 'Open navigation' }));
    const drawer = within(screen.getByRole('dialog', { name: 'Menu' }));
    expect(await drawer.findByRole('link', { name: 'Today, 1 open task' })).toBeInTheDocument();
    await user.click(
      await listsSection(drawer).findByRole('link', { name: 'Errands, 1 open task' }),
    );

    await waitFor(() => expect(router.state.location.pathname).toBe(`/lists/${errands.id}`));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('Sidebar_TabletDrawerNewList_ClosesTheDrawerOnTheNewList', async () => {
    setViewportWidth(viewports.tablet);
    stubListApi();
    const { user, router } = await renderShell('/account');
    await screen.findByRole('heading', { level: 1, name: 'Account' });
    await user.click(screen.getByRole('button', { name: 'Open navigation' }));
    const drawer = within(screen.getByRole('dialog', { name: 'Menu' }));
    await listsSection(drawer).findByRole('link', { name: 'Inbox, 0 open tasks' });

    await user.click(listsSection(drawer).getByRole('button', { name: 'New list' }));
    const dialog = screen.getByRole('dialog', { name: 'New list' });
    await user.type(within(dialog).getByLabelText('Name'), 'Groceries');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(router.state.location.pathname).toBe(`/lists/${NEW_LIST_ID}`));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
  });

  it('Sidebar_Mobile_NoListsSectionNoCountsAndNoListsRequest', async () => {
    setViewportWidth(viewports.mobile);
    const api = stubListApi();
    await renderShell('/account');
    await screen.findByRole('heading', { level: 1, name: 'Account' });

    expect(screen.queryByRole('navigation', { name: 'Lists' })).not.toBeInTheDocument();
    const bottomNav = within(screen.getByRole('navigation', { name: 'Main' }));
    expect(bottomNav.getAllByRole('link').map((link) => link.textContent)).toEqual([
      'Today',
      'Upcoming',
      'Completed',
      'Lists',
    ]);
    expect(api.callsTo('GET /task-lists')).toHaveLength(0);
  });
});
