import { act, screen, waitFor, within } from '@testing-library/react';
import { useState } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { queryKeys } from '../../shared/api/queryKeys';
import { problem } from '../../test/fetchStub';
import { stubListApi } from '../../test/listApi';
import { renderWithRouter } from '../../test/renderWithRouter';
import { inbox, makeTask, TIME_ZONE, TODAY, workList } from '../../test/taskApi';
import { DeleteListDialog } from './DeleteListDialog';
import { useLists } from './hooks';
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
  it('DeleteListDialog_Opened_AsksWithListNameAndAllItsTasks', async () => {
    stubListApi();
    const { dialog } = await openDialog();

    expect(dialog).toHaveTextContent("Delete list 'Work' and all its tasks? This can't be undone.");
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
});
