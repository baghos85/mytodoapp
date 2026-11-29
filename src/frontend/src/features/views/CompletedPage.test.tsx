import { screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { formatRelativeTime } from '../../shared/lib/dates';
import { problem } from '../../test/fetchStub';
import { renderRoute } from '../../test/renderWithProviders';
import { fixClock, makeTask, NOW, stubTaskApi, workList } from '../../test/taskApi';

async function renderCompleted() {
  const result = renderRoute('/completed');
  await screen.findByRole('heading', { level: 1, name: 'Completed' });
  return result;
}

const TWO_HOURS_AGO = new Date(NOW.getTime() - 2 * 60 * 60 * 1000).toISOString();
const YESTERDAY = new Date(NOW.getTime() - 26 * 60 * 60 * 1000).toISOString();

// The lazy page module, loaded up front so a cold transform can't exceed a wait (docs/LEARNINGS.md).
beforeAll(async () => {
  await import('./CompletedPage');
}, 30_000);

beforeEach(() => {
  fixClock();
});

afterEach(() => {
  vi.useRealTimers();
});

describe('CompletedPage', () => {
  it('CompletedPage_Loading_ShowsHeadingAtOnceAndSkeleton', async () => {
    const api = stubTaskApi([]);
    api.routes['GET /tasks/completed'] = () => new Promise<Response>(() => undefined);

    await renderCompleted();

    expect(await screen.findByText('Loading tasks…')).toBeInTheDocument();
  });

  it('CompletedPage_NoTasks_ShowsEmptyState', async () => {
    stubTaskApi([makeTask()]);
    await renderCompleted();

    expect(await screen.findByText('No completed tasks yet.')).toBeInTheDocument();
  });

  it('CompletedPage_LoadFails_ShowsErrorWithRetry', async () => {
    const api = stubTaskApi([]);
    api.routes['GET /tasks/completed'] = () => problem(500);
    await renderCompleted();

    expect(await screen.findByRole('alert')).toHaveTextContent("Couldn't load tasks.");
    expect(screen.getByRole('button', { name: 'Retry' })).toBeInTheDocument();
  });

  it('CompletedPage_Tasks_CheckedStruckWithListNameAndRelativeTimeNewestFirst', async () => {
    stubTaskApi([
      makeTask({ title: 'Older', isCompleted: true, completedAt: YESTERDAY }),
      makeTask({
        title: 'Newer',
        isCompleted: true,
        completedAt: TWO_HOURS_AGO,
        listId: workList.id,
        listName: 'Work',
      }),
    ]);
    await renderCompleted();

    await screen.findByRole('checkbox', { name: 'Newer' });
    const rows = within(screen.getByRole('main')).getAllByRole('listitem');
    expect(rows).toHaveLength(2);
    expect(within(rows[0] as HTMLElement).getByRole('checkbox', { name: 'Newer' })).toBeChecked();
    expect(rows[0]).toHaveTextContent('List: Work');
    expect(rows[0]).toHaveTextContent(`Completed ${formatRelativeTime(TWO_HOURS_AGO, NOW)}`);
    expect(rows[1]).toHaveTextContent(`Completed ${formatRelativeTime(YESTERDAY, NOW)}`);
    // Struck through (CSS), and the row's class marks it as done.
    expect(rows[0]?.className).toMatch(/done/);
    expect(screen.queryByText(/most recently completed/)).not.toBeInTheDocument();
  });

  it('CompletedPage_Truncated_ShowsNotice', async () => {
    stubTaskApi([makeTask({ isCompleted: true, completedAt: TWO_HOURS_AGO })], {
      truncated: true,
    });
    await renderCompleted();

    expect(
      await screen.findByText('Showing the 500 most recently completed tasks.'),
    ).toBeInTheDocument();
  });

  it('CompletedPage_Unchecked_UncompletesTaskAndOffersUndo', async () => {
    const task = makeTask({ title: 'Read book', isCompleted: true, completedAt: TWO_HOURS_AGO });
    const api = stubTaskApi([task]);
    const { user } = await renderCompleted();

    await user.click(await screen.findByRole('checkbox', { name: 'Read book' }));

    expect(await screen.findByText('Task marked as not done.')).toBeInTheDocument();
    await waitFor(() => expect(api.callsTo(`POST /tasks/${task.id}/uncomplete`)).toHaveLength(1));
    expect(screen.queryByRole('checkbox', { name: 'Read book' })).not.toBeInTheDocument();
    expect(await screen.findByText('No completed tasks yet.')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Undo' }));

    expect(await screen.findByRole('checkbox', { name: 'Read book' })).toBeChecked();
    await waitFor(() => expect(api.callsTo(`POST /tasks/${task.id}/complete`)).toHaveLength(1));
  });

  it('CompletedPage_UndoUncomplete_TaskReturnsAtTheTopWithNewCompletedAt', async () => {
    const older = makeTask({ title: 'Older', isCompleted: true, completedAt: YESTERDAY });
    const newer = makeTask({ title: 'Newer', isCompleted: true, completedAt: TWO_HOURS_AGO });
    const api = stubTaskApi([older, newer]);
    const { user } = await renderCompleted();

    await user.click(await screen.findByRole('checkbox', { name: 'Older' }));
    await waitFor(() => expect(api.callsTo(`POST /tasks/${older.id}/uncomplete`)).toHaveLength(1));
    await user.click(screen.getByRole('button', { name: 'Undo' }));
    await waitFor(() => expect(api.callsTo(`POST /tasks/${older.id}/complete`)).toHaveLength(1));

    // `complete` set a new completedAt (SPEC 4.6), so after the refetch it is the newest one.
    await waitFor(() => expect(api.callsTo('GET /tasks/completed').length).toBeGreaterThan(1));
    await waitFor(() => {
      const rows = within(screen.getByRole('main')).getAllByRole('listitem');
      expect(within(rows[0] as HTMLElement).getByRole('checkbox', { name: 'Older' })).toBeChecked();
      expect(rows[0]).toHaveTextContent(`Completed ${formatRelativeTime(NOW.toISOString(), NOW)}`);
    });
    expect(api.tasks.find((t) => t.id === older.id)?.completedAt).toBe(NOW.toISOString());
  });

  it('CompletedPage_UncompleteFails_RollsBackAndShowsErrorToast', async () => {
    const task = makeTask({ title: 'Read book', isCompleted: true, completedAt: TWO_HOURS_AGO });
    stubTaskApi([task], {
      extra: { [`POST /tasks/${task.id}/uncomplete`]: () => problem(500) },
    });
    const { user } = await renderCompleted();

    await user.click(await screen.findByRole('checkbox', { name: 'Read book' }));

    expect(
      await screen.findByText("Couldn't mark the task as not done. Please try again."),
    ).toBeInTheDocument();
    expect(screen.getByRole('checkbox', { name: 'Read book' })).toBeChecked();
  });
});
