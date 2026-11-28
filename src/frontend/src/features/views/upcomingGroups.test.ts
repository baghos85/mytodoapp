import { describe, expect, it } from 'vitest';
import { makeTask } from '../../test/taskApi';
import { groupByDueDate, upcomingHeading } from './upcomingGroups';

// Saturday 28 Nov 2026. A fixed locale keeps the expected strings stable on every machine.
const TODAY = '2026-11-28';
const LOCALE = 'en-US';

describe('upcomingHeading', () => {
  it.each([
    ['2026-11-29', 'Tomorrow'],
    ['2026-11-30', 'Monday, November 30'],
    ['2026-12-04', 'Friday, December 4'],
    ['2026-12-05', 'Saturday, December 5, 2026'],
    ['2027-03-01', 'Monday, March 1, 2027'],
  ])('upcomingHeading_%s_Is_%s', (dueDate, expected) => {
    expect(upcomingHeading(dueDate, TODAY, LOCALE)).toBe(expected);
  });

  it('upcomingHeading_AcrossDstChange_StaysOnTheCalendarDay', () => {
    // US DST ends on 1 Nov 2026; date-only math must not shift the weekday.
    expect(upcomingHeading('2026-11-02', '2026-10-31', LOCALE)).toBe('Monday, November 2');
  });
});

describe('groupByDueDate', () => {
  it('groupByDueDate_SortedTasks_GroupsConsecutiveDatesInOrder', () => {
    const a = makeTask({ dueDate: '2026-11-29' });
    const b = makeTask({ dueDate: '2026-11-29' });
    const c = makeTask({ dueDate: '2026-12-02' });

    expect(groupByDueDate([a, b, c])).toEqual([
      { dueDate: '2026-11-29', tasks: [a, b] },
      { dueDate: '2026-12-02', tasks: [c] },
    ]);
  });
});
