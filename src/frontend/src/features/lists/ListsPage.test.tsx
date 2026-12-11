import { act, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeAll, describe, expect, it, vi } from 'vitest';
import { problem } from '../../test/fetchStub';
import { makeList, NEW_LIST_ID, stubListApi } from '../../test/listApi';
import { renderRoute } from '../../test/renderWithProviders';
import { inbox, workList } from '../../test/taskApi';

async function renderLists() {
  const result = renderRoute('/lists');
  await screen.findByRole('heading', { level: 1, name: 'Lists' });
  return result;
}

/** The page itself: at the default (desktop) width the sidebar shows the lists and "New list" too. */
const main = () => within(screen.getByRole('main'));

function goOffline() {
  vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false);
  window.dispatchEvent(new Event('offline'));
}

// Lazy route modules this file navigates to, loaded up front (docs/LEARNINGS.md).
beforeAll(async () => {
  await Promise.all([import('./ListsPage'), import('./ListPage')]);
}, 30_000);

afterEach(() => {
  vi.restoreAllMocks();
});

describe('ListsPage', () => {
  it('ListsPage_Loading_ShowsHeadingAndSkeleton', async () => {
    const api = stubListApi();
    api.routes['GET /task-lists'] = () => new Promise<Response>(() => undefined);

    await renderLists();

    expect(await main().findByText('Loading lists…')).toBeInTheDocument();
  });

  it('ListsPage_Lists_ShowsEveryListInApiOrderWithCountsIncludingZeroAndLinks', async () => {
    const errands = makeList({
      id: '0193a1b2-0000-7000-8000-00000000a003',
      name: 'Errands',
      openTaskCount: 1,
    });
    stubListApi([{ ...inbox, openTaskCount: 3 }, errands, { ...workList, openTaskCount: 0 }]);
    await renderLists();

    const inboxLink = await main().findByRole('link', { name: 'Inbox, 3 open tasks' });
    const links = within(screen.getByRole('main')).getAllByRole('link');
    const names = ['Inbox, 3 open tasks', 'Errands, 1 open task', 'Work, 0 open tasks'];
    expect(links).toHaveLength(names.length);
    links.forEach((link, index) => expect(link).toHaveAccessibleName(names[index]));
    expect(inboxLink).toHaveAttribute('href', `/lists/${inbox.id}`);
    const workLink = main().getByRole('link', { name: 'Work, 0 open tasks' });
    expect(workLink).toHaveAttribute('href', `/lists/${workList.id}`);
    // The visible count is the number, also when it is 0 (SPEC 6.2 Counts).
    expect(within(workLink).getByText('0')).toBeInTheDocument();
  });

  it('ListsPage_LinkFollowed_OpensTheList', async () => {
    stubListApi();
    const { user, router } = await renderLists();

    await user.click(await main().findByRole('link', { name: 'Work, 0 open tasks' }));

    await waitFor(() => expect(router.state.location.pathname).toBe(`/lists/${workList.id}`));
  });

  it('ListsPage_LoadFails_ShowsErrorAndRetryLoadsLists', async () => {
    const api = stubListApi();
    const listsRoute = api.routes['GET /task-lists'];
    api.routes['GET /task-lists'] = () => problem(500);
    const { user } = await renderLists();

    expect(await screen.findByRole('alert')).toHaveTextContent("Couldn't load lists.");
    if (listsRoute) api.routes['GET /task-lists'] = listsRoute;
    await user.click(main().getByRole('button', { name: 'Retry' }));

    expect(await main().findByRole('link', { name: 'Inbox, 0 open tasks' })).toBeInTheDocument();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('ListsPage_OfflineWithNothingSaved_ShowsNotAvailableOffline', async () => {
    const api = stubListApi();
    api.routes['GET /task-lists'] = () => Promise.reject(new TypeError('Failed to fetch'));
    vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false);

    await renderLists();

    expect(await screen.findByText("This page isn't available offline.")).toBeInTheDocument();
    expect(main().queryByRole('button', { name: 'Retry' })).not.toBeInTheDocument();
  });

  it('ListsPage_Offline_KeepsListsAndDisablesNewListWithReason', async () => {
    const api = stubListApi();
    const { user } = await renderLists();
    await main().findByRole('link', { name: 'Inbox, 0 open tasks' });

    act(goOffline);

    const newList = main().getByRole('button', { name: 'New list' });
    expect(newList).toBeDisabled();
    expect(newList).toHaveAccessibleDescription(
      "You're offline. You need a connection to change lists.",
    );
    expect(main().getByRole('link', { name: 'Inbox, 0 open tasks' })).toBeInTheDocument();
    await user.click(newList);
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(api.callsTo('POST /task-lists')).toHaveLength(0);
  });

  it('ListsPage_NewList_CreatesListRefetchesListsAndNavigatesToIt', async () => {
    const api = stubListApi();
    const { user, router } = await renderLists();
    await main().findByRole('link', { name: 'Inbox, 0 open tasks' });

    await user.click(main().getByRole('button', { name: 'New list' }));
    const dialog = screen.getByRole('dialog', { name: 'New list' });
    await user.type(within(dialog).getByLabelText('Name'), '  Groceries  ');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(router.state.location.pathname).toBe(`/lists/${NEW_LIST_ID}`));
    expect(api.callsTo('POST /task-lists').map((r) => r.body)).toEqual([{ name: 'Groceries' }]);
    // `['lists']` was invalidated: refetched once after the create.
    expect(api.callsTo('GET /task-lists')).toHaveLength(2);
    // The desktop sidebar's Today count asks for `/tasks/today`, and the navigation for
    // `/assistant/status` (SPEC 11.14), which this lists-only stub doesn't serve.
    const shellRoutes = ['GET /tasks/today', 'GET /assistant/status'];
    expect(
      api.unhandled.filter((route) => !shellRoutes.some((shell) => route.startsWith(shell))),
    ).toEqual([]);
  });

  it('ListsPage_NewListCancelled_ClosesWithoutRequestAndReturnsFocus', async () => {
    const api = stubListApi();
    const { user } = await renderLists();
    const newList = main().getByRole('button', { name: 'New list' });

    await user.click(newList);
    const dialog = screen.getByRole('dialog', { name: 'New list' });
    await user.click(within(dialog).getByRole('button', { name: 'Cancel' }));

    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(newList).toHaveFocus();
    expect(api.callsTo('POST /task-lists')).toHaveLength(0);
  });
});
