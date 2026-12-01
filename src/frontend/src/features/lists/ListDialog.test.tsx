import { act, screen, waitFor, within } from '@testing-library/react';
import { useState } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { queryKeys } from '../../shared/api/queryKeys';
import { json, problem } from '../../test/fetchStub';
import { makeList, NEW_LIST_ID, stubListApi } from '../../test/listApi';
import { renderWithRouter } from '../../test/renderWithRouter';
import { inbox, makeTask, TIME_ZONE, TODAY, workList } from '../../test/taskApi';
import { useLists } from './hooks';
import { ListDialog } from './ListDialog';
import type { TaskListDto } from './types';

/** An opener button plus the dialog, and the list names (so `['lists']` has an active observer). */
function Harness({ list }: { list?: TaskListDto }) {
  const [open, setOpen] = useState(false);
  const lists = useLists();
  return (
    <main id="main-content">
      <h1>Start</h1>
      <button type="button" onClick={() => setOpen(true)}>
        Open dialog
      </button>
      <p data-testid="names">{lists.data?.items.map((l) => l.name).join(', ')}</p>
      <ListDialog open={open} list={list} onClose={() => setOpen(false)} />
    </main>
  );
}

async function openDialog(list?: TaskListDto) {
  const result = renderWithRouter(<Harness list={list} />);
  await waitFor(() => expect(screen.getByTestId('names')).not.toBeEmptyDOMElement());
  const opener = screen.getByRole('button', { name: 'Open dialog' });
  await result.user.click(opener);
  const dialog = screen.getByRole('dialog', { name: list ? 'Rename list' : 'New list' });
  return { ...result, opener, dialog, name: within(dialog).getByLabelText('Name') };
}

function goOffline() {
  vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false);
  window.dispatchEvent(new Event('offline'));
}

afterEach(() => {
  vi.restoreAllMocks();
});

describe('ListDialog (create)', () => {
  it('ListDialog_CreateValidName_PostsTrimmedNameInvalidatesListsAndNavigates', async () => {
    const api = stubListApi();
    const { user, router, dialog, name } = await openDialog();

    await user.type(name, ' Groceries ');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(await screen.findByRole('heading', { name: `List ${NEW_LIST_ID}` })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe(`/lists/${NEW_LIST_ID}`);
    expect(api.callsTo('POST /task-lists').map((r) => r.body)).toEqual([{ name: 'Groceries' }]);
    expect(api.callsTo('GET /task-lists')).toHaveLength(2);
  });

  it('ListDialog_BlankName_ShowsErrorAtFieldWithoutRequest', async () => {
    const api = stubListApi();
    const { user, dialog, name } = await openDialog();

    await user.type(name, '   ');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(name).toHaveAccessibleDescription('Enter a name.');
    expect(name).toBeInvalid();
    expect(name).toHaveFocus();
    expect(api.callsTo('POST /task-lists')).toHaveLength(0);
  });

  it('ListDialog_NameOver100CharsAfterTrim_ShowsErrorWithoutRequest', async () => {
    const api = stubListApi();
    const { user, dialog, name } = await openDialog();

    await user.click(name);
    await user.paste('x'.repeat(101));
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(name).toHaveAccessibleDescription('The name can be at most 100 characters.');
    expect(api.callsTo('POST /task-lists')).toHaveLength(0);
  });

  it('ListDialog_100CharsWithSurroundingSpaces_IsAccepted', async () => {
    const api = stubListApi();
    const { user, dialog, name } = await openDialog();

    await user.click(name);
    await user.paste(`  ${'x'.repeat(100)}  `);
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(api.callsTo('POST /task-lists')).toHaveLength(1));
    expect(api.callsTo('POST /task-lists')[0]?.body).toEqual({ name: 'x'.repeat(100) });
  });

  it('ListDialog_DuplicateName409_ShowsMessageAtFieldAndStaysOpen', async () => {
    const api = stubListApi();
    const { user, dialog, name, router } = await openDialog();

    await user.type(name, 'WORK');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    const error = await within(dialog).findByRole('alert');
    expect(error).toHaveTextContent('A list with this name already exists.');
    expect(name).toHaveAccessibleDescription('A list with this name already exists.');
    expect(name).toBeInvalid();
    expect(dialog).toHaveAttribute('open');
    expect(router.state.location.pathname).toBe('/start');
    expect(api.callsTo('POST /task-lists')).toHaveLength(1);
  });

  it('ListDialog_ListLimit409_ShowsMessageAtField', async () => {
    const many = Array.from({ length: 99 }, (_, i) =>
      makeList({
        id: `0193a1b2-0000-7000-8000-0000000b${String(i).padStart(4, '0')}`,
        name: `L${i}`,
      }),
    );
    stubListApi([inbox, ...many]);
    const { user, dialog, name } = await openDialog();

    await user.type(name, 'One more');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(
      'You can have at most 100 lists.',
    );
    expect(name).toHaveAccessibleDescription('You can have at most 100 lists.');
  });

  it('ListDialog_Server400ForName_ShowsItAtField', async () => {
    stubListApi([inbox], {
      'POST /task-lists': () =>
        problem(400, { errors: { name: ['The name must be between 1 and 100 characters.'] } }),
    });
    const { user, dialog, name } = await openDialog();

    await user.type(name, 'Groceries');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(
      'The name must be between 1 and 100 characters.',
    );
    expect(name).toHaveAccessibleDescription('The name must be between 1 and 100 characters.');
  });

  it('ListDialog_ServerError_ShowsFormErrorAndKeepsName', async () => {
    stubListApi([inbox], { 'POST /task-lists': () => problem(500) });
    const { user, dialog, name } = await openDialog();

    await user.type(name, 'Groceries');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(
      'Something went wrong. Please try again.',
    );
    expect(name).toHaveValue('Groceries');
  });

  it('ListDialog_Submitting_DisablesSave', async () => {
    stubListApi([inbox], { 'POST /task-lists': () => new Promise<Response>(() => undefined) });
    const { user, dialog, name } = await openDialog();

    await user.type(name, 'Groceries');
    const save = within(dialog).getByRole('button', { name: 'Save' });
    await user.click(save);

    await waitFor(() => expect(save).toHaveAttribute('aria-disabled', 'true'));
  });

  it('ListDialog_Offline_DisablesSaveWithReasonAndSendsNothing', async () => {
    const api = stubListApi();
    const { user, dialog, name } = await openDialog();

    act(goOffline);
    await user.type(name, 'Groceries{Enter}');

    const save = within(dialog).getByRole('button', { name: 'Save' });
    expect(save).toBeDisabled();
    expect(save).toHaveAccessibleDescription(
      "You're offline. You need a connection to change lists.",
    );
    expect(api.callsTo('POST /task-lists')).toHaveLength(0);
  });

  it('ListDialog_EscapeOrCancel_ClosesAndReturnsFocusToOpener', async () => {
    stubListApi();
    const { user, opener, dialog } = await openDialog();

    await user.keyboard('{Escape}');
    expect(dialog).not.toHaveAttribute('open');
    expect(opener).toHaveFocus();

    await user.click(opener);
    await user.click(within(dialog).getByRole('button', { name: 'Cancel' }));
    expect(dialog).not.toHaveAttribute('open');
    expect(opener).toHaveFocus();
  });

  it('ListDialog_Reopened_StartsEmpty', async () => {
    stubListApi();
    const { user, opener, dialog, name } = await openDialog();

    await user.type(name, 'Draft');
    await user.keyboard('{Escape}');
    await user.click(opener);

    expect(within(dialog).getByLabelText('Name')).toHaveValue('');
  });

  it('ListDialog_CreatePending_BlocksCancelEscapeAndCloseThenStillNavigates', async () => {
    let finish: (response: Response) => void = () => undefined;
    stubListApi([inbox], {
      'POST /task-lists': () =>
        new Promise<Response>((resolve) => {
          finish = resolve;
        }),
    });
    const { user, dialog, name, router } = await openDialog();

    await user.type(name, 'Groceries');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));
    await waitFor(() =>
      expect(within(dialog).getByRole('button', { name: 'Cancel' })).toBeDisabled(),
    );
    expect(within(dialog).getByRole('button', { name: 'Close' })).toBeDisabled();
    await user.keyboard('{Escape}');
    expect(dialog).toHaveAttribute('open');

    act(() => finish(json({ ...workList, id: NEW_LIST_ID, name: 'Groceries' }, 201)));

    expect(await screen.findByRole('heading', { name: `List ${NEW_LIST_ID}` })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe(`/lists/${NEW_LIST_ID}`);
  });
});

describe('ListDialog (rename)', () => {
  it('ListDialog_Rename_PrefillsNameAndInvalidatesListAndLists', async () => {
    const api = stubListApi();
    const { user, dialog, name, queryClient } = await openDialog(workList);
    queryClient.setQueryData(queryKeys.lists.detail(workList.id), workList);
    // Cached tasks carry `listName`, so the smart views are stale after a rename too.
    const today = queryKeys.tasks.today(TIME_ZONE, TODAY);
    queryClient.setQueryData(today, {
      items: [makeTask({ listId: workList.id })],
      truncated: false,
    });

    expect(name).toHaveValue('Work');
    await user.clear(name);
    await user.type(name, 'Office');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(dialog).not.toHaveAttribute('open'));
    expect(api.callsTo(`PUT /task-lists/${workList.id}`).map((r) => r.body)).toEqual([
      { name: 'Office' },
    ]);
    expect(queryClient.getQueryState(queryKeys.lists.detail(workList.id))?.isInvalidated).toBe(
      true,
    );
    expect(queryClient.getQueryState(today)?.isInvalidated).toBe(true);
    expect(await screen.findByText('Inbox, Office')).toBeInTheDocument();
  });

  it('ListDialog_RenameToSameNameOtherCasing_Succeeds', async () => {
    const api = stubListApi();
    const { user, dialog, name } = await openDialog(workList);

    await user.clear(name);
    await user.type(name, 'WORK');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(dialog).not.toHaveAttribute('open'));
    expect(api.callsTo(`PUT /task-lists/${workList.id}`)).toHaveLength(1);
    expect(await screen.findByText('Inbox, WORK')).toBeInTheDocument();
  });

  it('ListDialog_RenameToOtherListsName_Shows409AtField', async () => {
    const errands = makeList({ id: '0193a1b2-0000-7000-8000-00000000a003', name: 'Errands' });
    stubListApi([inbox, errands, workList]);
    const { user, dialog, name } = await openDialog(workList);

    await user.clear(name);
    await user.type(name, 'errands');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(
      'A list with this name already exists.',
    );
    expect(name).toHaveAccessibleDescription('A list with this name already exists.');
  });

  it('ListDialog_Rename404_ClosesWithErrorToastAndRefetchesLists', async () => {
    const api = stubListApi([inbox, workList], {
      [`PUT /task-lists/${workList.id}`]: () => problem(404, { detail: 'List not found.' }),
    });
    const { user, dialog, name } = await openDialog(workList);
    api.routes['GET /task-lists'] = () =>
      new Response(JSON.stringify({ items: [inbox] }), {
        headers: { 'Content-Type': 'application/json' },
      });

    await user.type(name, ' 2');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(await screen.findByText('This list no longer exists.')).toBeInTheDocument();
    expect(dialog).not.toHaveAttribute('open');
    await waitFor(() => expect(screen.getByTestId('names')).toHaveTextContent(/^Inbox$/));
  });

  it('ListDialog_Inbox_RefusesToRenameWithoutRequest', async () => {
    const api = stubListApi();
    // Not `openDialog`: the Inbox dialog has no name field.
    const { user } = renderWithRouter(<Harness list={inbox} />);
    const opener = screen.getByRole('button', { name: 'Open dialog' });
    await user.click(opener);
    const dialog = screen.getByRole('dialog', { name: 'Rename list' });

    expect(within(dialog).getByText("The Inbox can't be renamed.")).toBeInTheDocument();
    expect(within(dialog).queryByLabelText('Name')).not.toBeInTheDocument();
    expect(within(dialog).queryByRole('button', { name: 'Save' })).not.toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'OK' }));
    expect(dialog).not.toHaveAttribute('open');
    expect(opener).toHaveFocus();
    expect(api.requests.filter((r) => r.method !== 'GET')).toHaveLength(0);
  });
});
