import { describe, expect, it } from 'vitest';
import { queryKeys } from '../../shared/api/queryKeys';
import { inbox, makeTask, TIME_ZONE, TODAY, workList } from '../../test/taskApi';
import { compareOpenTasks, toCompletionState, withTaskState } from './taskCache';
import type { TaskCollectionDto, TaskDto } from './types';

const NOW = new Date('2026-11-29T04:00:00Z');

function collection(...items: TaskDto[]): TaskCollectionDto {
  return { items, truncated: false };
}

const titles = (data: TaskCollectionDto) => data.items.map((task) => task.title);

describe('compareOpenTasks', () => {
  it('compareOpenTasks_MixedTasks_SortsByDueDateNoneLastThenPriorityThenCreatedAt', () => {
    const tasks = [
      makeTask({ title: 'none', dueDate: null }),
      makeTask({ title: 'later', dueDate: '2026-12-01' }),
      makeTask({ title: 'low', dueDate: TODAY, priority: 'low' }),
      makeTask({ title: 'high', dueDate: TODAY, priority: 'high' }),
      makeTask({ title: 'old', dueDate: '2026-11-01' }),
      makeTask({ title: 'medium-new', dueDate: TODAY, createdAt: '2026-11-25T00:00:00Z' }),
      makeTask({ title: 'medium-old', dueDate: TODAY, createdAt: '2026-11-01T00:00:00.5Z' }),
    ];

    expect(tasks.sort(compareOpenTasks).map((t) => t.title)).toEqual([
      'old',
      'high',
      'medium-old',
      'medium-new',
      'low',
      'later',
      'none',
    ]);
  });
});

describe('withTaskState', () => {
  const today = queryKeys.tasks.today(TIME_ZONE, TODAY);
  const upcoming = queryKeys.tasks.upcoming(TIME_ZONE, TODAY);

  it('withTaskState_CompletedTaskInToday_RemovesIt', () => {
    const a = makeTask({ title: 'a' });
    const b = makeTask({ title: 'b' });

    const next = withTaskState(today, collection(a, b), toCompletionState(a, true, NOW));

    expect(titles(next)).toEqual(['b']);
  });

  it('withTaskState_UncompletedTaskDueToday_InsertsItInSortOrder', () => {
    const high = makeTask({ title: 'high', priority: 'high' });
    const low = makeTask({ title: 'low', priority: 'low' });
    const back = makeTask({ title: 'back', priority: 'medium', isCompleted: true });

    const next = withTaskState(today, collection(high, low), toCompletionState(back, false, NOW));

    expect(titles(next)).toEqual(['high', 'back', 'low']);
  });

  it('withTaskState_UncompletedTaskDueLater_JoinsUpcomingNotToday', () => {
    const later = makeTask({ title: 'later', dueDate: '2026-12-01', isCompleted: true });
    const open = toCompletionState(later, false, NOW);
    const data = collection();

    expect(titles(withTaskState(today, data, open))).toEqual([]);
    expect(titles(withTaskState(upcoming, data, open))).toEqual(['later']);
    // Nothing changed: the same object, so the cache isn't written.
    expect(withTaskState(today, data, open)).toBe(data);
  });

  it('withTaskState_CompletedTask_JoinsCompletedNewestFirst', () => {
    const earlier = makeTask({
      title: 'earlier',
      isCompleted: true,
      completedAt: TODAY + 'T10:00:00Z',
    });
    const done = toCompletionState(makeTask({ title: 'now' }), true, NOW);

    const next = withTaskState(queryKeys.tasks.completed, collection(earlier), done);

    expect(titles(next)).toEqual(['now', 'earlier']);
    expect(next.items[0]?.completedAt).toBe(NOW.toISOString());
  });

  it('withTaskState_ListViews_OnlyTheTasksOwnListChanges', () => {
    const task = makeTask({ title: 't', listId: inbox.id });
    const done = toCompletionState(task, true, NOW);

    const inboxOpen = withTaskState(queryKeys.tasks.list(inbox.id, 'open'), collection(task), done);
    const workOpen = collection(makeTask({ listId: workList.id }));
    const inboxAll = withTaskState(queryKeys.tasks.list(inbox.id, 'all'), collection(task), done);

    expect(inboxOpen.items).toHaveLength(0);
    expect(withTaskState(queryKeys.tasks.list(workList.id, 'open'), workOpen, done)).toBe(workOpen);
    expect(inboxAll.items[0]?.isCompleted).toBe(true);
  });

  it('toCompletionState_RollbackOfUncomplete_KeepsOriginalCompletedAt', () => {
    const original = makeTask({ isCompleted: true, completedAt: '2026-11-27T10:00:00Z' });

    expect(toCompletionState(original, true, NOW).completedAt).toBe('2026-11-27T10:00:00Z');
    expect(toCompletionState(original, false, NOW).completedAt).toBeNull();
  });
});
