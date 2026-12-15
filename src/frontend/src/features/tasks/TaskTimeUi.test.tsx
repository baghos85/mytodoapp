import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { formatTimeOnly } from '../../shared/lib/dates';
import { json, problem } from '../../test/fetchStub';
import { renderRoute } from '../../test/renderWithProviders';
import { fixClock, inbox, makeTask, stubTaskApi } from '../../test/taskApi';
import type { TaskDto } from './types';

// Task times and durations in the task dialog and the rows (SPEC 6.3, 12.6; issue #161).

const TOMORROW = '2026-11-29';
const TIME_NEEDS_DATE = 'Add a due date to set a time.';
const DURATION_NEEDS_TIME = 'Add a time to set a duration.';

type User = ReturnType<typeof renderRoute>['user'];

async function renderUpcoming() {
  const result = renderRoute('/upcoming');
  await screen.findByRole('heading', { level: 1, name: 'Upcoming' });
  return result;
}

async function renderToday() {
  const result = renderRoute('/today');
  await screen.findByRole('heading', { level: 1, name: 'Today' });
  return result;
}

async function openAddTask(user: User) {
  await user.click(screen.getByRole('button', { name: 'Add task' }));
  const dialog = screen.getByRole('dialog', { name: 'New task' });
  await waitFor(() => expect(within(dialog).getByLabelText('List')).toBeEnabled());
  return dialog;
}

async function openEdit(user: User, title: string) {
  await user.click(await screen.findByRole('button', { name: title }));
  const dialog = screen.getByRole('dialog', { name: 'Edit task' });
  await waitFor(() => expect(within(dialog).getByLabelText('List')).toBeEnabled());
  return dialog;
}

const timeInput = (dialog: HTMLElement) => within(dialog).getByLabelText('Time (optional)');
const durationSelect = (dialog: HTMLElement) => within(dialog).getByLabelText('Duration');

/** jsdom's time input has no typing support; a change event is what a browser sends once it is complete. */
function setTime(dialog: HTMLElement, value: string) {
  fireEvent.change(timeInput(dialog), { target: { value } });
}

function setDate(dialog: HTMLElement, value: string) {
  fireEvent.change(within(dialog).getByLabelText('Due date'), { target: { value } });
}

async function save(user: User, dialog: HTMLElement) {
  await user.click(within(dialog).getByRole('button', { name: 'Save' }));
  await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
}

beforeAll(async () => {
  // Lazy page modules, loaded up front so a cold transform can't exceed a wait (docs/LEARNINGS.md).
  await Promise.all([import('../views/UpcomingPage'), import('../views/TodayPage')]);
}, 30_000);

beforeEach(() => {
  fixClock();
});

afterEach(() => {
  vi.useRealTimers();
});

describe('TaskDialog time and duration', () => {
  it('TaskDialog_NoDueDate_DisablesTimeAndDurationWithVisibleReasons', async () => {
    stubTaskApi([]);
    const { user } = await renderUpcoming();
    const dialog = await openAddTask(user);

    await user.click(within(dialog).getByRole('button', { name: 'Clear date' }));

    expect(timeInput(dialog)).toBeDisabled();
    expect(timeInput(dialog)).toHaveAccessibleDescription(TIME_NEEDS_DATE);
    expect(within(dialog).getByText(TIME_NEEDS_DATE)).toBeVisible();
    expect(durationSelect(dialog)).toBeDisabled();
    expect(durationSelect(dialog)).toHaveAccessibleDescription(DURATION_NEEDS_TIME);
    expect(within(dialog).getByRole('button', { name: 'Clear time' })).toBeDisabled();
  });

  it('TaskDialog_DateWithoutTime_EnablesTimeButNotDuration', async () => {
    stubTaskApi([]);
    const { user } = await renderUpcoming();
    const dialog = await openAddTask(user);

    expect(timeInput(dialog)).toBeEnabled();
    expect(timeInput(dialog)).toHaveValue('');
    expect(timeInput(dialog)).not.toHaveAccessibleDescription(TIME_NEEDS_DATE);
    expect(durationSelect(dialog)).toBeDisabled();
    expect(durationSelect(dialog)).toHaveValue('');
  });

  it('TaskDialog_TimeChosen_PreselectsThirtyMinutesAndPostsBoth', async () => {
    const api = stubTaskApi([]);
    const { user } = await renderUpcoming();
    const dialog = await openAddTask(user);
    await user.type(within(dialog).getByLabelText('Title'), 'Dentist');

    setTime(dialog, '09:30');

    expect(durationSelect(dialog)).toBeEnabled();
    expect(durationSelect(dialog)).toHaveDisplayValue('30 min');
    await save(user, dialog);
    expect(api.callsTo(`POST /task-lists/${inbox.id}/tasks`)[0]?.body).toEqual({
      title: 'Dentist',
      notes: null,
      dueDate: TOMORROW,
      priority: 'medium',
      dueTime: '09:30',
      durationMinutes: 30,
    });
  });

  it('TaskDialog_DurationOptions_OfferNoneAndTheStandardLengths', async () => {
    stubTaskApi([]);
    const { user } = await renderUpcoming();
    const dialog = await openAddTask(user);
    setTime(dialog, '09:30');

    const options = within(durationSelect(dialog))
      .getAllByRole('option')
      .map((option) => option.textContent);

    expect(options).toEqual([
      'None',
      '15 min',
      '30 min',
      '45 min',
      '1 h',
      '1 h 30 min',
      '2 h',
      '3 h',
      '4 h',
      '6 h',
      '8 h',
      '12 h',
      '24 h',
    ]);
  });

  it('TaskDialog_OtherDurationOrNone_PostsWhatWasChosen', async () => {
    const api = stubTaskApi([]);
    const { user } = await renderUpcoming();

    let dialog = await openAddTask(user);
    await user.type(within(dialog).getByLabelText('Title'), 'Long');
    setTime(dialog, '14:00');
    await user.selectOptions(durationSelect(dialog), '1 h 30 min');
    await save(user, dialog);

    dialog = await openAddTask(user);
    await user.type(within(dialog).getByLabelText('Title'), 'Open-ended');
    setTime(dialog, '18:15');
    await user.selectOptions(durationSelect(dialog), 'None');
    await save(user, dialog);

    const bodies = api.callsTo(`POST /task-lists/${inbox.id}/tasks`).map((call) => call.body);
    expect(bodies).toMatchObject([
      { title: 'Long', dueTime: '14:00', durationMinutes: 90 },
      { title: 'Open-ended', dueTime: '18:15', durationMinutes: null },
    ]);
  });

  it('TaskDialog_EditTimedTask_ShowsItsTimeAndDuration', async () => {
    stubTaskApi([
      makeTask({ title: 'Gym', dueDate: TOMORROW, dueTime: '07:45', durationMinutes: 60 }),
    ]);
    const { user } = await renderUpcoming();

    const dialog = await openEdit(user, 'Gym');

    expect(timeInput(dialog)).toHaveValue('07:45');
    expect(durationSelect(dialog)).toHaveDisplayValue('1 h');
    expect(within(dialog).getByRole('button', { name: 'Clear time' })).toBeEnabled();
  });

  it('TaskDialog_ClearDate_ClearsTimeAndDurationAndPutsNulls', async () => {
    const task = makeTask({
      title: 'Gym',
      dueDate: TOMORROW,
      dueTime: '07:45',
      durationMinutes: 60,
    });
    const api = stubTaskApi([task]);
    const { user } = await renderUpcoming();
    const dialog = await openEdit(user, 'Gym');

    await user.click(within(dialog).getByRole('button', { name: 'Clear date' }));

    expect(timeInput(dialog)).toHaveValue('');
    expect(timeInput(dialog)).toBeDisabled();
    expect(durationSelect(dialog)).toHaveValue('');
    expect(durationSelect(dialog)).toBeDisabled();
    // A new date doesn't bring back what the button cleared.
    setDate(dialog, TOMORROW);
    expect(timeInput(dialog)).toHaveValue('');
    await user.click(within(dialog).getByRole('button', { name: 'Clear date' }));
    await save(user, dialog);
    expect(api.callsTo(`PUT /tasks/${task.id}`)[0]?.body).toMatchObject({
      dueDate: null,
      dueTime: null,
      durationMinutes: null,
    });
  });

  it('TaskDialog_ClearTime_ClearsDurationKeepsDateAndPutsNulls', async () => {
    const task = makeTask({
      title: 'Gym',
      dueDate: TOMORROW,
      dueTime: '07:45',
      durationMinutes: 60,
    });
    const api = stubTaskApi([task]);
    const { user } = await renderUpcoming();
    const dialog = await openEdit(user, 'Gym');

    await user.click(within(dialog).getByRole('button', { name: 'Clear time' }));

    expect(timeInput(dialog)).toHaveValue('');
    expect(durationSelect(dialog)).toHaveValue('');
    expect(durationSelect(dialog)).toBeDisabled();
    // A new time after the button starts from the default again.
    setTime(dialog, '08:00');
    expect(durationSelect(dialog)).toHaveDisplayValue('30 min');
    await user.click(within(dialog).getByRole('button', { name: 'Clear time' }));
    await save(user, dialog);
    expect(api.callsTo(`PUT /tasks/${task.id}`)[0]?.body).toEqual({
      title: 'Gym',
      notes: null,
      dueDate: TOMORROW,
      priority: 'medium',
      listId: inbox.id,
      dueTime: null,
      durationMinutes: null,
    });
  });

  it('TaskDialog_SaveWithoutTouchingTime_StillSendsTimeAndDuration', async () => {
    // The dialog never relies on "missing = keep the stored value" (SPEC 4.6, endpoint 13).
    const task = makeTask({
      title: 'Gym',
      dueDate: TOMORROW,
      dueTime: '07:45',
      durationMinutes: 60,
    });
    const untimed = makeTask({ title: 'Call mum', dueDate: TOMORROW });
    const api = stubTaskApi([task, untimed]);
    const { user } = await renderUpcoming();

    await save(user, await openEdit(user, 'Gym'));
    await save(user, await openEdit(user, 'Call mum'));

    expect(api.callsTo(`PUT /tasks/${task.id}`)[0]?.body).toMatchObject({
      dueTime: '07:45',
      durationMinutes: 60,
    });
    const body = api.callsTo(`PUT /tasks/${untimed.id}`)[0]?.body;
    expect(body).toHaveProperty('dueTime', null);
    expect(body).toHaveProperty('durationMinutes', null);
  });

  it('TaskDialog_TaskWithUnlistedDuration_OffersAndKeepsIt', async () => {
    // E.g. 25 minutes, set by the assistant (SPEC 6.3).
    const task = makeTask({
      title: 'Nap',
      dueDate: TOMORROW,
      dueTime: '13:00',
      durationMinutes: 25,
    });
    const api = stubTaskApi([task]);
    const { user } = await renderUpcoming();
    const dialog = await openEdit(user, 'Nap');

    expect(durationSelect(dialog)).toHaveDisplayValue('25 min');
    const options = within(durationSelect(dialog)).getAllByRole('option');
    expect(options.map((o) => o.textContent).slice(0, 4)).toEqual([
      'None',
      '15 min',
      '25 min',
      '30 min',
    ]);
    await save(user, dialog);
    expect(api.callsTo(`PUT /tasks/${task.id}`)[0]?.body).toMatchObject({ durationMinutes: 25 });
  });

  it('TaskDialog_TimeChangedOnTaskWithoutDuration_KeepsNone', async () => {
    const task = makeTask({ title: 'Call', dueDate: TOMORROW, dueTime: '09:00' });
    const api = stubTaskApi([task]);
    const { user } = await renderUpcoming();
    const dialog = await openEdit(user, 'Call');
    expect(durationSelect(dialog)).toHaveDisplayValue('None');

    setTime(dialog, '10:00');

    expect(durationSelect(dialog)).toHaveDisplayValue('None');
    await save(user, dialog);
    expect(api.callsTo(`PUT /tasks/${task.id}`)[0]?.body).toMatchObject({
      dueTime: '10:00',
      durationMinutes: null,
    });
  });

  it('TaskDialog_TimeEmptiedWhileRetyped_DisablesDurationThenBringsItBack', async () => {
    // A browser's time input is empty while one part is retyped (e.g. the hour).
    stubTaskApi([
      makeTask({ title: 'Gym', dueDate: TOMORROW, dueTime: '07:45', durationMinutes: 120 }),
    ]);
    const { user } = await renderUpcoming();
    const dialog = await openEdit(user, 'Gym');

    setTime(dialog, '');
    expect(durationSelect(dialog)).toHaveValue('');
    expect(durationSelect(dialog)).toBeDisabled();
    setTime(dialog, '08:45');

    expect(durationSelect(dialog)).toHaveDisplayValue('2 h');
  });

  it('TaskDialog_TimeRetypedWithDurationNone_KeepsDurationNone', async () => {
    // A browser sends '' while the hour is retyped, then the complete time: Duration must not
    // switch to the 30 min default that only a genuinely new time gets.
    const task = makeTask({
      title: 'Gym',
      dueDate: TOMORROW,
      dueTime: '09:00',
      durationMinutes: null,
    });
    const api = stubTaskApi([task]);
    const { user } = await renderUpcoming();
    const dialog = await openEdit(user, 'Gym');
    expect(durationSelect(dialog)).toHaveDisplayValue('None');

    setTime(dialog, '');
    expect(timeInput(dialog)).toHaveValue('');
    expect(durationSelect(dialog)).toBeDisabled();
    setTime(dialog, '10:00');

    expect(durationSelect(dialog)).toHaveDisplayValue('None');
    await save(user, dialog);
    expect(api.callsTo(`PUT /tasks/${task.id}`)[0]?.body).toMatchObject({
      dueTime: '10:00',
      durationMinutes: null,
    });
  });

  it('TaskDialog_DateEmptiedWhileRetyped_DisablesTimeThenBringsTimeAndDurationBack', async () => {
    stubTaskApi([
      makeTask({ title: 'Gym', dueDate: TOMORROW, dueTime: '07:45', durationMinutes: 120 }),
    ]);
    const { user } = await renderUpcoming();
    const dialog = await openEdit(user, 'Gym');

    setDate(dialog, '');
    expect(timeInput(dialog)).toHaveValue('');
    expect(timeInput(dialog)).toBeDisabled();
    expect(durationSelect(dialog)).toHaveValue('');
    setDate(dialog, '2026-11-30');

    expect(timeInput(dialog)).toHaveValue('07:45');
    expect(durationSelect(dialog)).toHaveDisplayValue('2 h');
  });

  it('TaskDialog_Server400OnTimeAndDuration_ShowsEachMessageAtItsField', async () => {
    stubTaskApi([], {
      extra: {
        [`POST /task-lists/${inbox.id}/tasks`]: () =>
          problem(400, {
            errors: {
              dueTime: ['A time needs a due date.'],
              durationMinutes: ['The duration must be between 5 minutes and 24 hours.'],
            },
          }),
      },
    });
    const { user } = await renderUpcoming();
    const dialog = await openAddTask(user);
    await user.type(within(dialog).getByLabelText('Title'), 'Dentist');
    setTime(dialog, '09:30');

    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(await within(dialog).findByText('A time needs a due date.')).toBeInTheDocument();
    expect(timeInput(dialog)).toHaveAccessibleDescription('A time needs a due date.');
    expect(timeInput(dialog)).toHaveAttribute('aria-invalid', 'true');
    expect(durationSelect(dialog)).toHaveAccessibleDescription(
      'The duration must be between 5 minutes and 24 hours.',
    );
    expect(within(dialog).queryByText(/Something went wrong/)).not.toBeInTheDocument();
  });
});

describe('TaskRow time and duration', () => {
  const nineThirty = formatTimeOnly('09:30');

  async function rowOf(title: string) {
    const button = await screen.findByRole('button', { name: title });
    const row = button.closest('li');
    if (!row) throw new Error(`No row for ${title}`);
    return row;
  }

  it('TaskRow_TimeAndDuration_ShowsShortTextAndSpeaksItInFull', async () => {
    stubTaskApi([makeTask({ title: 'Dentist', dueTime: '09:30', durationMinutes: 60 })]);
    await renderToday();

    const row = await rowOf('Dentist');

    expect(within(row).getByText(`${nineThirty} · 1 h`)).toHaveAttribute('aria-hidden', 'true');
    expect(within(row).getByText(`at ${nineThirty} for 1 hour`)).toHaveClass('visually-hidden');
  });

  it('TaskRow_TimeWithoutDuration_ShowsOnlyTheTime', async () => {
    stubTaskApi([makeTask({ title: 'Call', dueTime: '09:30' })]);
    await renderToday();

    const row = await rowOf('Call');

    expect(within(row).getByText(nineThirty)).toBeInTheDocument();
    expect(within(row).getByText(`at ${nineThirty}`)).toBeInTheDocument();
    expect(row).not.toHaveTextContent(' for ');
  });

  it('TaskRow_UntimedTask_ShowsNoTime', async () => {
    stubTaskApi([makeTask({ title: 'Someday' })]);
    await renderToday();

    const row = await rowOf('Someday');

    expect(row).not.toHaveTextContent(/\bat \d/);
  });

  it('TodayPage_TimedAndUntimedTasks_ShowsServerOrderTimedFirst', async () => {
    stubTaskApi([
      makeTask({ title: 'Untimed high', priority: 'high' }),
      makeTask({ title: 'Late', dueTime: '17:00' }),
      makeTask({ title: 'Early', dueTime: '08:00', durationMinutes: 15 }),
    ]);
    await renderToday();

    const today = await screen.findByRole('region', { name: 'Today' });
    await within(today).findByRole('button', { name: 'Early' });
    const titles = within(today)
      .getAllByRole('listitem')
      .map((row) => row.querySelector('button')?.textContent);
    expect(titles).toEqual(['Early', 'Late', 'Untimed high']);
  });

  it('TodayPage_CachedTaskWithoutTimeFields_ReadsThemAsNull', async () => {
    // A response the service worker cached before task times existed (SPEC 7.5, ADR-037).
    const old: Partial<TaskDto> = makeTask({ title: 'Old' });
    delete old.dueTime;
    delete old.durationMinutes;
    const api = stubTaskApi([]);
    api.routes[api.todayPath] = () => json({ items: [old], truncated: false });
    const { user } = await renderToday();

    const row = await rowOf('Old');
    expect(row).not.toHaveTextContent(/\bat \d/);
    await user.click(within(row).getByRole('button', { name: 'Old' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit task' });
    expect(timeInput(dialog)).toHaveValue('');
    expect(durationSelect(dialog)).toHaveValue('');
  });
});
