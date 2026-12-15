import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { queryKeys } from '../../shared/api/queryKeys';
import { formatDateOnly } from '../../shared/lib/dates';
import { json, noContent, problem } from '../../test/fetchStub';
import { renderApp, renderRoute } from '../../test/renderWithProviders';
import { fixClock, inbox, makeTask, NOW, stubTaskApi, workList } from '../../test/taskApi';

const TASK_GONE =
  'This task or its list no longer exists. Close the dialog to see the current tasks.';

const CHOOSE_LIST = 'Choose another list.';

async function renderUpcoming() {
  const result = renderRoute('/upcoming');
  await screen.findByRole('heading', { level: 1, name: 'Upcoming' });
  return result;
}

function headings() {
  return within(screen.getByRole('main'))
    .getAllByRole('heading', { level: 2 })
    .map((h) => h.textContent);
}

async function openAddTask(user: Awaited<ReturnType<typeof renderUpcoming>>['user']) {
  await user.click(screen.getByRole('button', { name: 'Add task' }));
  const dialog = screen.getByRole('dialog', { name: 'New task' });
  // The list select is filled once `GET /task-lists` answered.
  await waitFor(() => expect(within(dialog).getByLabelText('List')).toBeEnabled());
  return dialog;
}

// The lazy page module, loaded up front so a cold transform can't exceed a wait (docs/LEARNINGS.md).
beforeAll(async () => {
  await import('./UpcomingPage');
}, 30_000);

beforeEach(() => {
  fixClock();
});

afterEach(() => {
  vi.useRealTimers();
});

describe('UpcomingPage', () => {
  it('UpcomingPage_Loading_ShowsHeadingAtOnceAndSkeleton', async () => {
    const api = stubTaskApi([]);
    api.routes[api.upcomingPath] = () => new Promise<Response>(() => undefined);

    await renderUpcoming();

    expect(await screen.findByText('Loading tasks…')).toBeInTheDocument();
  });

  it('UpcomingPage_NoTasks_ShowsEmptyState', async () => {
    stubTaskApi([makeTask({ dueDate: '2026-11-28' })]);
    await renderUpcoming();

    expect(await screen.findByText('No upcoming tasks.')).toBeInTheDocument();
  });

  it('UpcomingPage_LoadFails_ShowsErrorWithRetry', async () => {
    const api = stubTaskApi([]);
    api.routes[api.upcomingPath] = () => problem(503);
    await renderUpcoming();

    expect(await screen.findByRole('alert')).toHaveTextContent("Couldn't load tasks.");
    const retry = screen.getByRole('button', { name: 'Retry' });
    expect(retry).toBeEnabled();
    expect(retry).not.toHaveAttribute('aria-disabled');
  });

  it('UpcomingPage_Tasks_GroupedUnderTomorrowWeekdayAndFullDateHeadings', async () => {
    // Today is Saturday 28 Nov 2026 in the test zone.
    stubTaskApi([
      makeTask({ title: 'Later', dueDate: '2026-12-05' }),
      makeTask({ title: 'Sunday A', dueDate: '2026-11-29' }),
      makeTask({ title: 'Friday', dueDate: '2026-12-04' }),
      makeTask({ title: 'Sunday B', dueDate: '2026-11-29', priority: 'high' }),
      makeTask({ title: 'Monday', dueDate: '2026-11-30' }),
    ]);
    await renderUpcoming();
    await screen.findByRole('region', { name: 'Tomorrow' });

    const weekday = (date: string) =>
      formatDateOnly(date, { weekday: 'long', month: 'long', day: 'numeric' });
    expect(headings()).toEqual([
      'Tomorrow',
      weekday('2026-11-30'),
      weekday('2026-12-04'),
      formatDateOnly('2026-12-05', { dateStyle: 'full' }),
    ]);
    const tomorrow = screen.getByRole('region', { name: 'Tomorrow' });
    // Server order within a day: priority desc.
    expect(
      within(tomorrow)
        .getAllByRole('checkbox')
        .map((c) => c.closest('li')?.querySelector('button')?.textContent),
    ).toEqual(['Sunday B', 'Sunday A']);
  });

  it('UpcomingPage_AddTask_OpensDialogWithInboxTomorrowAndMedium', async () => {
    stubTaskApi([]);
    const { user } = await renderUpcoming();

    const dialog = await openAddTask(user);

    expect(within(dialog).getByLabelText('Title')).toHaveValue('');
    expect(within(dialog).getByLabelText('Due date')).toHaveValue('2026-11-29');
    expect(within(dialog).getByLabelText('Priority')).toHaveValue('medium');
    expect(within(dialog).getByLabelText('List')).toHaveValue(inbox.id);
  });

  it('UpcomingPage_Offline_DisablesAddTaskWithReason', async () => {
    stubTaskApi([]);
    await renderUpcoming();

    act(() => {
      vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false);
      window.dispatchEvent(new Event('offline'));
    });

    const add = screen.getByRole('button', { name: 'Add task' });
    expect(add).toBeDisabled();
    expect(add).toHaveAccessibleDescription(
      "You're offline. You need a connection to change tasks.",
    );
  });
});

describe('TaskDialog', () => {
  it('TaskDialog_CreateSaved_PostsFieldsClosesReturnsFocusAndShowsTask', async () => {
    const api = stubTaskApi([]);
    const { user } = await renderUpcoming();
    const opener = screen.getByRole('button', { name: 'Add task' });
    const dialog = await openAddTask(user);

    await user.type(within(dialog).getByLabelText('Title'), 'Dentist');
    await user.type(within(dialog).getByLabelText('Notes'), 'Bring card');
    await user.selectOptions(within(dialog).getByLabelText('Priority'), 'high');
    await user.selectOptions(within(dialog).getByLabelText('List'), workList.id);
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(api.callsTo(`POST /task-lists/${workList.id}/tasks`)[0]?.body).toEqual({
      title: 'Dentist',
      notes: 'Bring card',
      dueDate: '2026-11-29',
      priority: 'high',
      dueTime: null,
      durationMinutes: null,
    });
    expect(opener).toHaveFocus();
    const tomorrow = await screen.findByRole('region', { name: 'Tomorrow' });
    expect(within(tomorrow).getByRole('button', { name: 'Dentist' })).toBeInTheDocument();
  });

  it('TaskDialog_EmptyTitle_ShowsErrorAtTitleWithoutRequest', async () => {
    const api = stubTaskApi([]);
    const { user } = await renderUpcoming();
    const dialog = await openAddTask(user);

    await user.type(within(dialog).getByLabelText('Title'), '   ');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    const title = within(dialog).getByLabelText('Title');
    expect(within(dialog).getByRole('alert')).toHaveTextContent('Enter a title.');
    expect(title).toHaveAttribute('aria-invalid', 'true');
    expect(title).toHaveAccessibleDescription('Enter a title.');
    expect(title).toHaveFocus();
    expect(api.callsTo(`POST /task-lists/${inbox.id}/tasks`)).toHaveLength(0);
  });

  it('TaskDialog_Server400_ShowsEachMessageAtItsField', async () => {
    stubTaskApi([], {
      extra: {
        [`POST /task-lists/${inbox.id}/tasks`]: () =>
          problem(400, {
            errors: {
              title: ['The title must be between 1 and 200 characters.'],
              dueDate: ['The due date must be between 2000-01-01 and 2099-12-31.'],
            },
          }),
      },
    });
    const { user } = await renderUpcoming();
    const dialog = await openAddTask(user);

    await user.type(within(dialog).getByLabelText('Title'), 'x');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(await within(dialog).findByText(/title must be/)).toBeInTheDocument();
    expect(within(dialog).getByLabelText('Title')).toHaveAccessibleDescription(
      'The title must be between 1 and 200 characters.',
    );
    expect(within(dialog).getByLabelText('Due date')).toHaveAccessibleDescription(
      'The due date must be between 2000-01-01 and 2099-12-31.',
    );
    expect(screen.getByRole('dialog', { name: 'New task' })).toBeInTheDocument();
  });

  it('TaskDialog_WhileSubmitting_DisablesSave', async () => {
    stubTaskApi([], {
      extra: {
        [`POST /task-lists/${inbox.id}/tasks`]: () => new Promise<Response>(() => undefined),
      },
    });
    const { user } = await renderUpcoming();
    const dialog = await openAddTask(user);

    await user.type(within(dialog).getByLabelText('Title'), 'Dentist');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(within(dialog).getByRole('button', { name: 'Save' })).toHaveAttribute(
      'aria-disabled',
      'true',
    );
  });

  it('TaskDialog_Escape_ClosesWithoutSavingAndReturnsFocus', async () => {
    const api = stubTaskApi([]);
    const { user } = await renderUpcoming();
    const opener = screen.getByRole('button', { name: 'Add task' });
    const dialog = await openAddTask(user);
    await user.type(within(dialog).getByLabelText('Title'), 'Dentist');

    await user.keyboard('{Escape}');

    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(opener).toHaveFocus();
    expect(api.requests.filter((r) => r.method !== 'GET')).toHaveLength(0);
    // Opening again starts empty.
    const reopened = await openAddTask(user);
    expect(within(reopened).getByLabelText('Title')).toHaveValue('');
  });

  it('TaskDialog_EditClearDateAndMove_PutsEveryFieldAndReturnsFocusToRow', async () => {
    const task = makeTask({
      title: 'Dentist',
      notes: 'Bring card',
      dueDate: '2026-11-30',
      priority: 'low',
    });
    const api = stubTaskApi([task]);
    const { user } = await renderUpcoming();
    const row = await screen.findByRole('button', { name: 'Dentist' });

    await user.click(row);
    const dialog = screen.getByRole('dialog', { name: 'Edit task' });
    await waitFor(() => expect(within(dialog).getByLabelText('List')).toBeEnabled());
    expect(within(dialog).getByLabelText('Title')).toHaveValue('Dentist');
    expect(within(dialog).getByLabelText('Notes')).toHaveValue('Bring card');
    expect(within(dialog).getByLabelText('Due date')).toHaveValue('2026-11-30');
    expect(within(dialog).getByLabelText('Priority')).toHaveValue('low');

    await user.type(within(dialog).getByLabelText('Title'), ' at 9');
    await user.click(within(dialog).getByRole('button', { name: 'Clear date' }));
    await user.selectOptions(within(dialog).getByLabelText('List'), workList.id);
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(api.callsTo(`PUT /tasks/${task.id}`)[0]?.body).toEqual({
      title: 'Dentist at 9',
      notes: 'Bring card',
      dueDate: null,
      priority: 'low',
      listId: workList.id,
      dueTime: null,
      durationMinutes: null,
    });
    // Without a due date the task left Upcoming, so focus goes to the page heading, not <body>.
    expect(await screen.findByText('No upcoming tasks.')).toBeInTheDocument();
    expect(screen.getByRole('heading', { level: 1, name: 'Upcoming' })).toHaveFocus();
  });

  it('TaskDialog_Save404_ShowsFormErrorWithoutRelyingOnDetail', async () => {
    const task = makeTask({ title: 'Dentist', dueDate: '2026-11-30' });
    stubTaskApi([task], { extra: { ['PUT /tasks/' + task.id]: () => problem(404) } });
    const { user } = await renderUpcoming();
    await user.click(await screen.findByRole('button', { name: 'Dentist' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit task' });
    await waitFor(() => expect(within(dialog).getByLabelText('List')).toBeEnabled());

    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    // The dialog keeps its own wording (quick add has no dialog, see TodayPage.test.tsx).
    expect(await within(dialog).findByRole('alert')).toHaveTextContent(
      'This task or its list no longer exists. Close the dialog to see the current tasks.',
    );
  });

  it.each(['Cancel', 'Close'])(
    'TaskDialog_Save404Then%s_KeepsDialogThenShowsCurrentTasksAndFocusesHeading',
    async (closeButton) => {
      const task = makeTask({ title: 'Dentist', dueDate: '2026-11-30' });
      const other = makeTask({ title: 'Groceries', dueDate: '2026-12-01' });
      const api = stubTaskApi([task, other]);
      const { user } = await renderUpcoming();
      await user.click(await screen.findByRole('button', { name: 'Dentist' }));
      const dialog = screen.getByRole('dialog', { name: 'Edit task' });
      await waitFor(() => expect(within(dialog).getByLabelText('List')).toBeEnabled());
      await user.type(within(dialog).getByLabelText('Title'), ' at 9');
      api.tasks.splice(api.tasks.indexOf(task), 1); // deleted on another device

      await user.keyboard('{Enter}');

      expect(await within(dialog).findByRole('alert')).toHaveTextContent(TASK_GONE);
      await waitFor(() =>
        expect(screen.queryByRole('button', { name: 'Dentist' })).not.toBeInTheDocument(),
      );
      // The refetch leaves the dialog alone: message, typed text and focus.
      expect(dialog).toHaveAttribute('open');
      expect(within(dialog).getByRole('alert')).toHaveTextContent(TASK_GONE);
      expect(within(dialog).getByLabelText('Title')).toHaveValue('Dentist at 9');
      expect(within(dialog).getByLabelText('Title')).toHaveFocus();

      await user.click(within(dialog).getByRole('button', { name: closeButton }));

      expect(screen.getByRole('button', { name: 'Groceries' })).toBeInTheDocument();
      expect(screen.getByRole('heading', { level: 1, name: 'Upcoming' })).toHaveFocus();
      expect(api.callsTo(`PUT /tasks/${task.id}`)).toHaveLength(1);
    },
  );

  it('TaskDialog_Delete404_KeepsMessageThenShowsCurrentTasksAndFocusesHeading', async () => {
    const task = makeTask({ title: 'Dentist', dueDate: '2026-11-30' });
    const api = stubTaskApi([task]);
    const { user } = await renderUpcoming();
    await user.click(await screen.findByRole('button', { name: 'Dentist' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit task' });
    await user.click(within(dialog).getByRole('button', { name: 'Delete' }));
    const confirm = screen.getByRole('dialog', { name: 'Delete this task?' });
    api.tasks.splice(0, 1); // deleted on another device

    await user.click(within(confirm).getByRole('button', { name: 'Delete' }));

    expect(await within(confirm).findByRole('alert')).toHaveTextContent(TASK_GONE);
    expect(await screen.findByText('No upcoming tasks.')).toBeInTheDocument();
    expect(confirm).toHaveAttribute('open');
    expect(within(confirm).getByRole('alert')).toHaveTextContent(TASK_GONE);

    await user.click(within(confirm).getByRole('button', { name: 'Cancel' }));
    await user.click(within(dialog).getByRole('button', { name: 'Cancel' }));

    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(screen.getByRole('heading', { level: 1, name: 'Upcoming' })).toHaveFocus();
    expect(api.callsTo(`DELETE /tasks/${task.id}`)).toHaveLength(1);
  });

  it('TaskDialog_SaveTargetListGone_SelectDropsItAndUserPicksAnother', async () => {
    const task = makeTask({ title: 'Dentist', dueDate: '2026-11-30' });
    const lists = [inbox, workList];
    const api = stubTaskApi([task], { lists });
    const { user } = await renderUpcoming();
    await user.click(await screen.findByRole('button', { name: 'Dentist' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit task' });
    const select = within(dialog).getByLabelText('List');
    await waitFor(() => expect(select).toBeEnabled());
    await user.selectOptions(select, workList.id);
    lists.pop(); // deleted on another device

    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(TASK_GONE);
    await waitFor(() =>
      expect(within(select).queryByRole('option', { name: 'Work' })).not.toBeInTheDocument(),
    );
    // Never shown as (or silently switched to) another list: the user chooses.
    expect(select).toHaveDisplayValue('Unavailable');
    expect(within(select).getByRole('option', { name: 'Unavailable' })).toBeDisabled();
    expect(api.callsTo(`PUT /tasks/${task.id}`)).toHaveLength(1);

    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    // Replaces the alert that says to close the dialog; nothing is sent.
    expect(within(dialog).getByRole('alert')).toHaveTextContent(CHOOSE_LIST);
    expect(select).toHaveAttribute('aria-invalid', 'true');
    expect(select).toHaveAccessibleDescription(CHOOSE_LIST);
    expect(select).toHaveFocus();
    expect(api.callsTo(`PUT /tasks/${task.id}`)).toHaveLength(1);

    await user.selectOptions(select, inbox.id);

    expect(within(dialog).queryByRole('alert')).not.toBeInTheDocument();
    expect(select).not.toHaveAttribute('aria-invalid');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(api.callsTo(`PUT /tasks/${task.id}`)[1]?.body).toMatchObject({ listId: inbox.id });
    expect(screen.getByRole('button', { name: 'Dentist' })).toHaveFocus();
  });

  it('TaskDialog_ListGoneBeforeSave_MarksFieldFocusesFirstInvalidAndSendsNothing', async () => {
    const task = makeTask({ title: 'Dentist', dueDate: '2026-11-30', listId: workList.id });
    const api = stubTaskApi([task], { lists: [inbox] });
    const { user } = await renderUpcoming();
    await user.click(await screen.findByRole('button', { name: 'Dentist' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit task' });
    const select = within(dialog).getByLabelText('List');
    await waitFor(() => expect(select).toBeEnabled());
    expect(select).not.toHaveAttribute('aria-invalid');
    const title = within(dialog).getByLabelText('Title');
    await user.clear(title);

    await user.keyboard('{Enter}');

    // Both fields are marked; focus goes to the first one.
    expect(title).toHaveAccessibleDescription('Enter a title.');
    expect(select).toHaveAccessibleDescription(CHOOSE_LIST);
    expect(title).toHaveFocus();

    await user.type(title, 'Dentist at 9{Enter}');

    expect(title).not.toHaveAttribute('aria-invalid');
    expect(select).toHaveFocus();

    act(() => {
      vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false);
      window.dispatchEvent(new Event('offline'));
    });

    // Offline: Save is disabled as always and nothing is requested; the message stays until a list is
    // chosen.
    expect(within(dialog).getByRole('button', { name: 'Save' })).toBeDisabled();
    const listRequests = api.callsTo('GET /task-lists').length;
    fireEvent.submit(title);
    expect(api.callsTo('GET /task-lists')).toHaveLength(listRequests);
    expect(select).toHaveAccessibleDescription(CHOOSE_LIST);
    await user.selectOptions(select, inbox.id);
    expect(select).not.toHaveAttribute('aria-invalid');
    expect(api.requests.filter((r) => r.method !== 'GET')).toHaveLength(0);
  });

  it('TaskDialog_TaskGoneAfterChoosingAnotherList_ShowsTaskGoneMessage', async () => {
    const task = makeTask({ title: 'Dentist', dueDate: '2026-11-30', listId: workList.id });
    const api = stubTaskApi([task], { lists: [inbox] });
    const { user } = await renderUpcoming();
    await user.click(await screen.findByRole('button', { name: 'Dentist' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit task' });
    const select = within(dialog).getByLabelText('List');
    await waitFor(() => expect(select).toBeEnabled());
    api.tasks.splice(0, 1); // deleted with its list on another device
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));
    expect(within(dialog).getByRole('alert')).toHaveTextContent(CHOOSE_LIST);

    await user.selectOptions(select, inbox.id);
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(TASK_GONE);
    expect(select).not.toHaveAttribute('aria-invalid');
    expect(api.callsTo(`PUT /tasks/${task.id}`)).toHaveLength(1);
  });

  it('TaskDialog_CachedListsOlderThanTheList_RefetchesOnceThenSaveKeepsTheList', async () => {
    const task = makeTask({ title: 'Dentist', dueDate: '2026-11-30', listId: workList.id });
    const api = stubTaskApi([task]);
    let items = [inbox];
    let hold = Promise.resolve();
    api.routes['GET /task-lists'] = async () => {
      await hold;
      return json({ items });
    };
    // Production query defaults: the lists stay fresh for 30 s.
    const { user, router } = renderApp('/completed');
    await screen.findByRole('link', { name: /^Inbox/ });
    items = [inbox, workList]; // created on another device
    vi.setSystemTime(NOW.getTime() + 10_000);
    await act(() => router.navigate('/upcoming'));
    await user.click(await screen.findByRole('button', { name: 'Dentist' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit task' });
    const select = within(dialog).getByLabelText('List');
    expect(select).toHaveDisplayValue('Unavailable');
    expect(api.callsTo('GET /task-lists')).toHaveLength(1);
    let release: () => void = () => undefined;
    hold = new Promise<void>((resolve) => (release = resolve));
    const title = within(dialog).getByLabelText('Title');

    await user.type(title, ' at 9{Enter}');

    expect(select).toHaveAccessibleDescription(CHOOSE_LIST);
    expect(select).toHaveFocus();
    // Saving again while the refetch runs doesn't start another one.
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));
    expect(select).toHaveAccessibleDescription(CHOOSE_LIST);
    expect(select).toHaveFocus();

    await act(async () => release());

    await waitFor(() => expect(select).toHaveDisplayValue('Work'));
    expect(within(dialog).queryByText(CHOOSE_LIST)).not.toBeInTheDocument();
    expect(select).not.toHaveAttribute('aria-invalid');
    expect(select).toHaveFocus();
    expect(title).toHaveValue('Dentist at 9');
    expect(api.callsTo('GET /task-lists')).toHaveLength(2);
    expect(api.callsTo(`PUT /tasks/${task.id}`)).toHaveLength(0);

    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(api.callsTo(`PUT /tasks/${task.id}`)[0]?.body).toMatchObject({
      title: 'Dentist at 9',
      listId: workList.id,
    });
  });

  it('TaskDialog_RefetchAfterBlockedSaveFails_KeepsMessageAndNextSaveLetsTheServerDecide', async () => {
    const task = makeTask({ title: 'Dentist', dueDate: '2026-11-30', listId: workList.id });
    const api = stubTaskApi([task]);
    api.routes['GET /task-lists'] = () => json({ items: [inbox] });
    const { user, queryClient } = await renderUpcoming();
    await user.click(await screen.findByRole('button', { name: 'Dentist' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit task' });
    const select = within(dialog).getByLabelText('List');
    await waitFor(() => expect(select).toBeEnabled());
    api.routes['GET /task-lists'] = () => problem(500);

    await user.click(within(dialog).getByRole('button', { name: 'Save' }));
    await waitFor(() =>
      expect(queryClient.getQueryState(queryKeys.lists.all)?.status).toBe('error'),
    );

    expect(select).toHaveAccessibleDescription(CHOOSE_LIST);
    expect(api.callsTo(`PUT /tasks/${task.id}`)).toHaveLength(0);

    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(api.callsTo(`PUT /tasks/${task.id}`)[0]?.body).toMatchObject({ listId: workList.id });
  });

  it('TaskDialog_Server400OnList_StaysVisibleAfterListsRefetch', async () => {
    const task = makeTask({ title: 'Dentist', dueDate: '2026-11-30' });
    stubTaskApi([task], {
      extra: {
        [`PUT /tasks/${task.id}`]: () =>
          problem(400, { errors: { listId: ['The list is not valid.'] } }),
      },
    });
    const { user, queryClient } = await renderUpcoming();
    await user.click(await screen.findByRole('button', { name: 'Dentist' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit task' });
    const select = within(dialog).getByLabelText('List');
    await waitFor(() => expect(select).toBeEnabled());
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));
    await within(dialog).findByText('The list is not valid.');

    await act(() => queryClient.refetchQueries({ queryKey: queryKeys.lists.all }));

    expect(select).toHaveAttribute('aria-invalid', 'true');
    expect(select).toHaveAccessibleDescription('The list is not valid.');
  });

  it('TaskDialog_InvalidDueDateAndListGone_MarksBothAndFocusesDueDate', async () => {
    const task = makeTask({ title: 'Dentist', dueDate: '2026-11-30', listId: workList.id });
    const api = stubTaskApi([task], { lists: [inbox] });
    const { user } = await renderUpcoming();
    await user.click(await screen.findByRole('button', { name: 'Dentist' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit task' });
    const select = within(dialog).getByLabelText('List');
    await waitFor(() => expect(select).toBeEnabled());
    const dueDate = within(dialog).getByLabelText('Due date');
    await user.clear(dueDate);
    await user.type(dueDate, '1999-12-31');

    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(dueDate).toHaveAttribute('aria-invalid', 'true');
    expect(select).toHaveAccessibleDescription(CHOOSE_LIST);
    expect(dueDate).toHaveFocus();
    expect(api.callsTo(`PUT /tasks/${task.id}`)).toHaveLength(0);
  });

  it('TaskDialog_InvalidDueDateAlone_FocusesDueDate', async () => {
    const task = makeTask({ title: 'Dentist', dueDate: '2026-11-30' });
    const api = stubTaskApi([task]);
    const { user } = await renderUpcoming();
    await user.click(await screen.findByRole('button', { name: 'Dentist' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit task' });
    const select = within(dialog).getByLabelText('List');
    await waitFor(() => expect(select).toBeEnabled());
    const dueDate = within(dialog).getByLabelText('Due date');
    await user.clear(dueDate);
    await user.type(dueDate, '1999-12-31');

    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(dueDate).toHaveAttribute('aria-invalid', 'true');
    expect(select).not.toHaveAttribute('aria-invalid');
    expect(dueDate).toHaveFocus();
    expect(api.callsTo(`PUT /tasks/${task.id}`)).toHaveLength(0);
  });

  it('TaskDialog_NewlyChosenListGoneToo_ShowsMessageOnlyOnTheNextSave', async () => {
    const task = makeTask({
      title: 'Dentist',
      dueDate: '2026-11-30',
      listId: '0193a1b2-0000-7000-8000-00000000a003', // deleted on another device
    });
    const lists = [inbox, workList];
    stubTaskApi([task], { lists });
    const { user, queryClient } = await renderUpcoming();
    await user.click(await screen.findByRole('button', { name: 'Dentist' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit task' });
    const select = within(dialog).getByLabelText('List');
    await waitFor(() => expect(select).toBeEnabled());
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));
    expect(select).toHaveAccessibleDescription(CHOOSE_LIST);

    await user.selectOptions(select, workList.id);
    lists.pop(); // this one too
    await act(() => queryClient.refetchQueries({ queryKey: queryKeys.lists.all }));

    await waitFor(() => expect(select).toHaveDisplayValue('Unavailable'));
    expect(within(dialog).queryByText(CHOOSE_LIST)).not.toBeInTheDocument();
    expect(select).not.toHaveAttribute('aria-invalid');

    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(select).toHaveAccessibleDescription(CHOOSE_LIST);
  });

  it('TaskDialog_ListsNeverLoaded_SaveStillSendsTheTasksList', async () => {
    const task = makeTask({ title: 'Dentist', dueDate: '2026-11-30' });
    const api = stubTaskApi([task], { extra: { 'GET /task-lists': () => problem(500) } });
    const { user } = await renderUpcoming();
    await user.click(await screen.findByRole('button', { name: 'Dentist' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit task' });
    await waitFor(() =>
      expect(within(dialog).getByLabelText('List')).toHaveDisplayValue('Unavailable'),
    );

    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(api.callsTo(`PUT /tasks/${task.id}`)[0]?.body).toMatchObject({ listId: inbox.id });
  });

  it('TaskDialog_ListsRefetchFailed_UnknownListIsStillSent', async () => {
    // The cached lists may be older than the task: its list can be a new one.
    const task = makeTask({ title: 'Dentist', dueDate: '2026-11-30', listId: workList.id });
    const api = stubTaskApi([task], { lists: [inbox] });
    const { user, queryClient } = await renderUpcoming();
    await user.click(await screen.findByRole('button', { name: 'Dentist' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit task' });
    await waitFor(() => expect(within(dialog).getByLabelText('List')).toBeEnabled());
    api.routes['GET /task-lists'] = () => problem(500);
    await act(() => queryClient.refetchQueries({ queryKey: queryKeys.lists.all }));
    expect(within(dialog).getByLabelText('List')).toHaveDisplayValue('Unavailable');

    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(api.callsTo(`PUT /tasks/${task.id}`)).toHaveLength(1));
    expect(within(dialog).queryByText(CHOOSE_LIST)).not.toBeInTheDocument();
  });

  it('TaskDialog_Create404_KeepsDialogAndTextAndRefetchesListsAndTasks', async () => {
    const api = stubTaskApi([]);
    const { user } = await renderUpcoming();
    const dialog = await openAddTask(user);
    api.routes[`POST /task-lists/${inbox.id}/tasks`] = () => problem(404);
    const before = {
      lists: api.callsTo('GET /task-lists').length,
      tasks: api.callsTo(api.upcomingPath).length,
    };

    await user.type(within(dialog).getByLabelText('Title'), 'Dentist');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(TASK_GONE);
    await waitFor(() => {
      expect(api.callsTo('GET /task-lists')).toHaveLength(before.lists + 1);
      expect(api.callsTo(api.upcomingPath)).toHaveLength(before.tasks + 1);
    });
    expect(dialog).toHaveAttribute('open');
    expect(within(dialog).getByLabelText('Title')).toHaveValue('Dentist');
    expect(api.callsTo(`POST /task-lists/${inbox.id}/tasks`)).toHaveLength(1);
  });

  it('TaskDialog_Save500_DoesNotRefetch', async () => {
    const task = makeTask({ title: 'Dentist', dueDate: '2026-11-30' });
    stubTaskApi([task], { extra: { [`PUT /tasks/${task.id}`]: () => problem(500) } });
    const { user, queryClient } = await renderUpcoming();
    await user.click(await screen.findByRole('button', { name: 'Dentist' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit task' });
    await waitFor(() => expect(within(dialog).getByLabelText('List')).toBeEnabled());
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries');

    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(await within(dialog).findByRole('alert')).toBeInTheDocument();
    expect(invalidate).not.toHaveBeenCalled();
  });

  it('TaskDialog_Cancel_ReturnsFocusToTheRow', async () => {
    stubTaskApi([makeTask({ title: 'Dentist', dueDate: '2026-11-30' })]);
    const { user } = await renderUpcoming();
    const row = await screen.findByRole('button', { name: 'Dentist' });

    await user.click(row);
    await user.click(
      within(screen.getByRole('dialog', { name: 'Edit task' })).getByRole('button', {
        name: 'Cancel',
      }),
    );

    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(row).toHaveFocus();
  });

  it('TaskDialog_DeleteConfirmed_DeletesTaskShowsToastAndFocusesHeading', async () => {
    const task = makeTask({ title: 'Dentist', dueDate: '2026-11-30' });
    const api = stubTaskApi([task]);
    const { user } = await renderUpcoming();

    await user.click(await screen.findByRole('button', { name: 'Dentist' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit task' });
    await user.click(within(dialog).getByRole('button', { name: 'Delete' }));
    const confirm = screen.getByRole('dialog', { name: 'Delete this task?' });
    expect(within(confirm).getByText('Dentist')).toBeInTheDocument();
    expect(api.callsTo(`DELETE /tasks/${task.id}`)).toHaveLength(0);

    await user.click(within(confirm).getByRole('button', { name: 'Delete' }));

    expect(await screen.findByText('Task deleted.')).toBeInTheDocument();
    expect(api.callsTo(`DELETE /tasks/${task.id}`)).toHaveLength(1);
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(screen.getByText('No upcoming tasks.')).toBeInTheDocument();
    expect(screen.getByRole('heading', { level: 1, name: 'Upcoming' })).toHaveFocus();
  });

  describe('delete cancelled while pending', () => {
    async function cancelPendingDelete() {
      const task = makeTask({ title: 'Dentist', dueDate: '2026-11-30' });
      const api = stubTaskApi([task]);
      const finish: ((response: Response) => void)[] = [];
      api.routes[`DELETE /tasks/${task.id}`] = () =>
        new Promise<Response>((resolve) => finish.push(resolve));
      const { user } = await renderUpcoming();
      await user.click(await screen.findByRole('button', { name: 'Dentist' }));
      const dialog = screen.getByRole('dialog', { name: 'Edit task' });
      const openConfirm = async () => {
        await user.click(within(dialog).getByRole('button', { name: 'Delete' }));
        return screen.getByRole('dialog', { name: 'Delete this task?' });
      };
      const confirm = await openConfirm();
      await user.click(within(confirm).getByRole('button', { name: 'Delete' }));
      await waitFor(() => expect(finish).toHaveLength(1));
      await user.click(within(confirm).getByRole('button', { name: 'Cancel' }));
      return {
        user,
        openConfirm,
        deletes: () => api.callsTo(`DELETE /tasks/${task.id}`),
        respond: (response: Response) => act(async () => finish[0]?.(response)),
      };
    }

    it('TaskDialog_PendingDeleteReopenedAndConfirmed_SendsOneDeleteAndShowsToast', async () => {
      const { user, openConfirm, deletes, respond } = await cancelPendingDelete();

      // Reopened, cancelled with Esc, and reopened once more.
      await openConfirm();
      await user.keyboard('{Escape}');
      const confirm = await openConfirm();
      await user.click(within(confirm).getByRole('button', { name: 'Delete' }));
      await respond(noContent());

      expect(deletes()).toHaveLength(1);
      expect(await screen.findByText('Task deleted.')).toBeInTheDocument();
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    });

    it('TaskDialog_PendingDeleteReopenedThenFails_ShowsErrorAndCanRetry', async () => {
      const { user, openConfirm, deletes, respond } = await cancelPendingDelete();

      const confirm = await openConfirm();
      await respond(problem(500));

      expect(await within(confirm).findByRole('alert')).toHaveTextContent('Something went wrong');
      await user.click(within(confirm).getByRole('button', { name: 'Delete' }));
      await waitFor(() => expect(deletes()).toHaveLength(2));
    }, 15_000); // longer than `findBy*`, so a failure shows its assertion

    it('TaskDialog_PendingDeleteFailsWhileCancelled_ReopeningShowsTheErrorOnce', async () => {
      const { user, openConfirm, respond } = await cancelPendingDelete();

      await respond(problem(500));
      const confirm = await openConfirm();

      expect(await within(confirm).findByRole('alert')).toHaveTextContent('Something went wrong');
      // Seen and cancelled: the next confirmation starts clean.
      await user.click(within(confirm).getByRole('button', { name: 'Cancel' }));
      expect(within(await openConfirm()).queryByRole('alert')).not.toBeInTheDocument();
    }, 15_000);
  });

  it('TaskDialog_DeleteCancelled_KeepsTaskAndEditDialog', async () => {
    const task = makeTask({ title: 'Dentist', dueDate: '2026-11-30' });
    const api = stubTaskApi([task]);
    const { user } = await renderUpcoming();

    await user.click(await screen.findByRole('button', { name: 'Dentist' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit task' });
    const deleteButton = within(dialog).getByRole('button', { name: 'Delete' });
    await user.click(deleteButton);
    const confirm = screen.getByRole('dialog', { name: 'Delete this task?' });
    await user.click(within(confirm).getByRole('button', { name: 'Cancel' }));

    expect(screen.queryByRole('dialog', { name: 'Delete this task?' })).not.toBeInTheDocument();
    expect(screen.getByRole('dialog', { name: 'Edit task' })).toBeInTheDocument();
    expect(deleteButton).toHaveFocus();
    expect(api.callsTo(`DELETE /tasks/${task.id}`)).toHaveLength(0);
  });

  it('TaskDialog_GoesOffline_DisablesSaveAndDeleteWithReason', async () => {
    stubTaskApi([makeTask({ title: 'Dentist', dueDate: '2026-11-30' })]);
    const { user } = await renderUpcoming();
    await user.click(await screen.findByRole('button', { name: 'Dentist' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit task' });

    act(() => {
      vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false);
      window.dispatchEvent(new Event('offline'));
    });

    for (const name of ['Save', 'Delete']) {
      const button = within(dialog).getByRole('button', { name });
      expect(button).toBeDisabled();
      expect(button).toHaveAccessibleDescription(
        "You're offline. You need a connection to change tasks.",
      );
    }
  });
});
