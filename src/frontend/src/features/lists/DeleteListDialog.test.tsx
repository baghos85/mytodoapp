import { act, screen, waitFor, within } from '@testing-library/react';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { apiFetch } from '../../shared/api/client';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { queryKeys } from '../../shared/api/queryKeys';
import { json, noContent, problem } from '../../test/fetchStub';
import { stubListApi } from '../../test/listApi';
import { renderWithRouter } from '../../test/renderWithRouter';
import { inbox, makeTask, TIME_ZONE, TODAY, workList } from '../../test/taskApi';
import { DeleteListDialog } from './DeleteListDialog';
import { useList, useLists } from './hooks';
import type { TaskListDto } from './types';

function Harness({ list }: { list: TaskListDto }) {
  const [open, setOpen] = useState(false);
  const lists = useLists();
  return (
    <main id="main-content">
      <h1>Start</h1>
      <button type="button" onClick={() => setOpen(true)}>
        Delete…
      </button>
      <p data-testid="names">{lists.data?.items.map((l) => l.name).join(', ')}</p>
      <DeleteListDialog open={open} list={list} onClose={() => setOpen(false)} />
    </main>
  );
}

async function openDialog(list: TaskListDto = workList) {
  const result = renderWithRouter(<Harness list={list} />);
  await waitFor(() => expect(screen.getByTestId('names')).not.toBeEmptyDOMElement());
  const opener = screen.getByRole('button', { name: 'Delete…' });
  await result.user.click(opener);
  const dialog = screen.getByRole('dialog', { name: 'Delete list' });
  return { ...result, opener, dialog };
}

afterEach(() => {
  vi.restoreAllMocks();
});

describe('DeleteListDialog', () => {
  it('DeleteListDialog_Opened_AsksWithListNameAndOpenPlusCompletedCount', async () => {
    const list = { ...workList, openTaskCount: 2, completedTaskCount: 3 };
    stubListApi([inbox, list]);
    const { dialog } = await openDialog(list);

    expect(
      within(dialog).getByText("Delete list 'Work' and its 5 tasks? This can't be undone."),
    ).toBeVisible();
  });

  it('DeleteListDialog_EmptyList_ShowsZeroAsANumber', async () => {
    stubListApi();
    const { dialog } = await openDialog();

    expect(dialog).toHaveTextContent("Delete list 'Work' and its 0 tasks? This can't be undone.");
  });

  it('DeleteListDialog_OneTask_UsesSingular', async () => {
    const list = { ...workList, openTaskCount: 1, completedTaskCount: 0 };
    stubListApi([inbox, list]);
    const { dialog } = await openDialog(list);

    expect(
      within(dialog).getByText("Delete list 'Work' and its 1 task? This can't be undone."),
    ).toBeVisible();
  });

  it('DeleteListDialog_OnlyCompletedTasks_CountsThem', async () => {
    const list = { ...workList, openTaskCount: 0, completedTaskCount: 4 };
    stubListApi([inbox, list]);
    const { dialog } = await openDialog(list);

    expect(dialog).toHaveTextContent("Delete list 'Work' and its 4 tasks? This can't be undone.");
  });

  it('DeleteListDialog_Confirmed_DeletesDropsListQueriesInvalidatesAndGoesToLists', async () => {
    const api = stubListApi();
    const { user, dialog, router, queryClient } = await openDialog();
    // Cached data of the list being deleted, of another list, and a smart view.
    queryClient.setQueryData(queryKeys.lists.detail(workList.id), workList);
    queryClient.setQueryData(queryKeys.tasks.list(workList.id, 'open'), {
      items: [],
      truncated: false,
    });
    queryClient.setQueryData(queryKeys.tasks.list(workList.id, 'completed'), {
      items: [],
      truncated: false,
    });
    queryClient.setQueryData(queryKeys.tasks.list(inbox.id, 'open'), {
      items: [],
      truncated: false,
    });
    const today = queryKeys.tasks.today(TIME_ZONE, TODAY);
    queryClient.setQueryData(today, { items: [makeTask()], truncated: false });

    await user.click(within(dialog).getByRole('button', { name: 'Delete' }));

    expect(await screen.findByRole('heading', { name: 'All lists' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/lists');
    expect(await screen.findByText('List deleted.')).toBeInTheDocument();
    expect(api.callsTo(`DELETE /task-lists/${workList.id}`)).toHaveLength(1);
    // The deleted list's own queries are gone; everything else under ['lists'] / ['tasks'] is stale.
    expect(queryClient.getQueryState(queryKeys.lists.detail(workList.id))).toBeUndefined();
    expect(queryClient.getQueryState(queryKeys.tasks.list(workList.id, 'open'))).toBeUndefined();
    expect(
      queryClient.getQueryState(queryKeys.tasks.list(workList.id, 'completed')),
    ).toBeUndefined();
    expect(queryClient.getQueryState(queryKeys.tasks.list(inbox.id, 'open'))?.isInvalidated).toBe(
      true,
    );
    expect(queryClient.getQueryState(today)?.isInvalidated).toBe(true);
    // ['lists'] had an observer (the page), so it was refetched rather than only marked stale.
    await waitFor(() => expect(api.callsTo('GET /task-lists')).toHaveLength(2));
    expect(queryClient.getQueryData<{ items: TaskListDto[] }>(queryKeys.lists.all)?.items).toEqual([
      inbox,
    ]);
  });

  it('DeleteListDialog_Cancel_ClosesWithoutRequestAndReturnsFocus', async () => {
    const api = stubListApi();
    const { user, dialog, opener } = await openDialog();

    await user.click(within(dialog).getByRole('button', { name: 'Cancel' }));

    expect(dialog).not.toHaveAttribute('open');
    expect(opener).toHaveFocus();
    expect(api.callsTo(`DELETE /task-lists/${workList.id}`)).toHaveLength(0);
  });

  it('DeleteListDialog_Escape_ClosesAndReturnsFocus', async () => {
    stubListApi();
    const { user, dialog, opener } = await openDialog();

    await user.keyboard('{Escape}');

    expect(dialog).not.toHaveAttribute('open');
    expect(opener).toHaveFocus();
  });

  it('DeleteListDialog_404_ClosesWithErrorToastRefetchesListsAndStays', async () => {
    const api = stubListApi([inbox, workList], {
      [`DELETE /task-lists/${workList.id}`]: () => problem(404, { detail: 'List not found.' }),
    });
    const { user, dialog, router } = await openDialog();
    const before = api.callsTo('GET /task-lists').length;

    await user.click(within(dialog).getByRole('button', { name: 'Delete' }));

    expect(await screen.findByText('This list no longer exists.')).toBeInTheDocument();
    expect(dialog).not.toHaveAttribute('open');
    expect(router.state.location.pathname).toBe('/start');
    await waitFor(() => expect(api.callsTo('GET /task-lists').length).toBe(before + 1));
  });

  it('DeleteListDialog_409_StaysOpenWithConflictMessageAndShowsCurrentCount', async () => {
    let current = { ...workList, openTaskCount: 5 };
    const api = stubListApi([inbox, current], {
      [`GET /task-lists/${workList.id}`]: () => json(current),
      [`DELETE /task-lists/${workList.id}`]: () => {
        // Another device added a task meanwhile.
        current = { ...current, openTaskCount: 6 };
        return problem(409, { detail: 'Server text is not shown.' });
      },
    });
    function CurrentList() {
      const list = useList(workList.id).data;
      return list ? <Harness list={list} /> : null;
    }
    const { user, router } = renderWithRouter(<CurrentList />);
    await user.click(await screen.findByRole('button', { name: 'Delete…' }));
    const dialog = screen.getByRole('dialog', { name: 'Delete list' });
    expect(dialog).toHaveTextContent("Delete list 'Work' and its 5 tasks?");

    await user.click(within(dialog).getByRole('button', { name: 'Delete' }));

    const alert = await within(dialog).findByRole('alert');
    expect(alert.textContent).toBe('This changed on another device. Please check and try again.');
    await waitFor(() => expect(dialog).toHaveTextContent("Delete list 'Work' and its 6 tasks?"));
    expect(dialog).toHaveAttribute('open');
    expect(router.state.location.pathname).toBe('/start');
    expect(api.callsTo(`DELETE /task-lists/${workList.id}`)).toHaveLength(1);
    const confirm = within(dialog).getByRole('button', { name: 'Delete' });
    expect(confirm).toBeEnabled();
    expect(confirm).not.toHaveAttribute('aria-disabled');
  });

  it('DeleteListDialog_ServerError_StaysOpenWithError', async () => {
    stubListApi([inbox, workList], {
      [`DELETE /task-lists/${workList.id}`]: () => problem(500),
    });
    const { user, dialog, router } = await openDialog();

    await user.click(within(dialog).getByRole('button', { name: 'Delete' }));

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(
      'Something went wrong. Please try again.',
    );
    expect(dialog).toHaveAttribute('open');
    expect(router.state.location.pathname).toBe('/start');
  });

  it('DeleteListDialog_Offline_DisablesDeleteWithReasonAndSendsNothing', async () => {
    const api = stubListApi();
    const { user, dialog } = await openDialog();

    act(() => {
      vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false);
      window.dispatchEvent(new Event('offline'));
    });

    const deleteButton = within(dialog).getByRole('button', { name: 'Delete' });
    expect(deleteButton).toBeDisabled();
    expect(deleteButton).toHaveAccessibleDescription(
      "You're offline. You need a connection to change lists.",
    );
    await user.click(deleteButton);
    expect(api.callsTo(`DELETE /task-lists/${workList.id}`)).toHaveLength(0);
  });

  it('DeleteListDialog_Inbox_RefusesToDeleteWithoutRequest', async () => {
    const api = stubListApi();
    const { user, dialog } = await openDialog(inbox);

    expect(within(dialog).getByText("The Inbox can't be deleted.")).toBeInTheDocument();
    expect(within(dialog).queryByRole('button', { name: 'Delete' })).not.toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'OK' }));
    expect(dialog).not.toHaveAttribute('open');
    expect(api.requests.filter((r) => r.method !== 'GET')).toHaveLength(0);
  });

  it('DeleteListDialog_RequestPending_BlocksCancelEscapeAndCloseThenStillNavigates', async () => {
    let finish: (response: Response) => void = () => undefined;
    stubListApi([inbox, workList], {
      [`DELETE /task-lists/${workList.id}`]: () =>
        new Promise<Response>((resolve) => {
          finish = resolve;
        }),
    });
    const { user, dialog, router } = await openDialog();

    await user.click(within(dialog).getByRole('button', { name: 'Delete' }));
    await waitFor(() =>
      expect(within(dialog).getByRole('button', { name: 'Cancel' })).toBeDisabled(),
    );
    expect(within(dialog).getByRole('button', { name: 'Close' })).toBeDisabled();
    await user.keyboard('{Escape}');
    expect(dialog).toHaveAttribute('open');

    act(() => finish(noContent()));

    expect(await screen.findByRole('heading', { name: 'All lists' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/lists');
    expect(await screen.findByText('List deleted.')).toBeInTheDocument();
  });

  it('DeleteListDialog_ForcedClosedAndReopenedWhilePending_SendsOneDeleteAndShowsResult', async () => {
    let finish: (response: Response) => void = () => undefined;
    const api = stubListApi([inbox, workList], {
      [`DELETE /task-lists/${workList.id}`]: () =>
        new Promise<Response>((resolve) => {
          finish = resolve;
        }),
    });
    const { user, dialog, opener } = await openDialog();
    await user.click(within(dialog).getByRole('button', { name: 'Delete' }));
    await waitFor(() =>
      expect(within(dialog).getByRole('button', { name: 'Cancel' })).toBeDisabled(),
    );

    // Chromium closes a dialog on the second Esc in a row, although `cancel` is prevented.
    act(() => (dialog as HTMLDialogElement).close());
    await user.click(opener);
    await user.click(within(dialog).getByRole('button', { name: 'Delete' }));
    await act(async () => finish(problem(500)));

    expect(await within(dialog).findByRole('alert')).toBeInTheDocument();
    expect(api.callsTo(`DELETE /task-lists/${workList.id}`)).toHaveLength(1);
  });
});

/** Stands in for the list page (#39): observes the list and its open tasks while the dialog runs. */
function ListPageHarness() {
  const [open, setOpen] = useState(false);
  const list = useList(workList.id);
  const tasks = useQuery({
    queryKey: queryKeys.tasks.list(workList.id, 'open'),
    queryFn: ({ signal }) =>
      apiFetch<unknown>(`/task-lists/${workList.id}/tasks?status=open`, { signal }),
  });
  return (
    <main id="main-content">
      <h1>{list.data?.name ?? 'Loading'}</h1>
      {tasks.isSuccess && <p>Tasks loaded</p>}
      <button type="button" onClick={() => setOpen(true)}>
        Delete…
      </button>
      <DeleteListDialog open={open} list={workList} onClose={() => setOpen(false)} />
    </main>
  );
}

describe('DeleteListDialog on the list page', () => {
  it('DeleteListDialog_FromListPage_LeavesPageBeforeDroppingCachesAndNeverRefetchesTheList', async () => {
    const api = stubListApi();
    const tasksPath = `GET /task-lists/${workList.id}/tasks?status=open`;
    api.routes[tasksPath] = () => json({ items: [], truncated: false });
    const { user, router, queryClient } = renderWithRouter(<ListPageHarness />);
    await screen.findByRole('heading', { name: 'Work' });
    await screen.findByText('Tasks loaded');

    await user.click(screen.getByRole('button', { name: 'Delete…' }));
    await user.click(
      within(screen.getByRole('dialog', { name: 'Delete list' })).getByRole('button', {
        name: 'Delete',
      }),
    );

    expect(await screen.findByRole('heading', { name: 'All lists' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/lists');
    await waitFor(() => {
      expect(queryClient.getQueryState(queryKeys.lists.detail(workList.id))).toBeUndefined();
      expect(queryClient.getQueryState(queryKeys.tasks.list(workList.id, 'open'))).toBeUndefined();
    });
    // Let any stray refetch start, then check that the deleted list was fetched only before the DELETE.
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(api.callsTo(`GET /task-lists/${workList.id}`)).toHaveLength(1);
    expect(api.callsTo(tasksPath)).toHaveLength(1);
    expect(api.callsTo(`DELETE /task-lists/${workList.id}`)).toHaveLength(1);
  });
});
