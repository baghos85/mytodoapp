import { describe, expect, it } from 'vitest';
import { makeTask } from '../../test/taskApi';
import { googleCalendarUrl } from './googleCalendar';

type CalendarTask = Parameters<typeof googleCalendarUrl>[0];

/** A task with a due date and, unless given, no time or duration. */
function task(overrides: Partial<CalendarTask> = {}): CalendarTask {
  return {
    title: 'Task',
    dueDate: '2026-12-15',
    dueTime: null,
    durationMinutes: null,
    ...overrides,
  };
}

function datesOf(href: string | null): string | null {
  return new URL(href ?? '').searchParams.get('dates');
}

describe('googleCalendarUrl', () => {
  it('GoogleCalendarUrl_DatedTask_PinsAllDayTemplateWithExclusiveEndDate', () => {
    // Google does not document this link (SPEC 6.3, 12.10): this test pins the exact format.
    expect(googleCalendarUrl(task({ title: 'Buy milk' }), 'Europe/Paris')).toBe(
      'https://calendar.google.com/calendar/render?action=TEMPLATE&text=Buy+milk' +
        '&dates=20261215%2F20261216&ctz=Europe%2FParis',
    );
  });

  it.each([
    ['end of month', '2026-11-30', '20261130/20261201'],
    ['end of year', '2026-12-31', '20261231/20270101'],
    ['leap day', '2028-02-28', '20280228/20280229'],
    ['after leap day', '2028-02-29', '20280229/20280301'],
    ['DST start in Europe', '2027-03-28', '20270328/20270329'],
  ])('GoogleCalendarUrl_%s_EndsOnTheNextCalendarDay', (_case, dueDate, dates) => {
    const url = new URL(googleCalendarUrl(task({ dueDate }), 'Europe/Paris') ?? '');

    expect(url.searchParams.get('dates')).toBe(dates);
  });

  it('GoogleCalendarUrl_NoDueDate_ReturnsNull', () => {
    expect(googleCalendarUrl(task({ dueDate: null }), 'Europe/Paris')).toBeNull();
  });

  it('GoogleCalendarUrl_InvalidDueDate_ReturnsNull', () => {
    expect(googleCalendarUrl(task({ dueDate: '2026-02-30' }), 'UTC')).toBeNull();
  });

  it('GoogleCalendarUrl_TitleWithSpecialCharacters_IsEncodedAndRoundTrips', () => {
    const title = 'Tea & cake #1 + 50% / café? =x';
    const href = googleCalendarUrl(task({ title }), 'America/Los_Angeles') ?? '';

    const url = new URL(href);
    expect(url.searchParams.get('text')).toBe(title);
    expect(url.searchParams.get('ctz')).toBe('America/Los_Angeles');
    // Nothing of the title leaks into other parameters or the fragment.
    expect(url.hash).toBe('');
    expect([...url.searchParams.keys()]).toEqual(['action', 'text', 'dates', 'ctz']);
  });

  it('GoogleCalendarUrl_TaskWithNotes_SendsOnlyTitleDateAndZone', () => {
    // Owner decision Q11: no notes (no `details`), no `location`.
    const task = makeTask({
      title: 'Dentist',
      notes: 'Private: door code 1234',
      dueDate: '2026-12-15',
    });

    const href = googleCalendarUrl(task, 'Europe/Paris') ?? '';

    const url = new URL(href);
    expect(url.origin + url.pathname).toBe('https://calendar.google.com/calendar/render');
    expect([...url.searchParams.keys()]).toEqual(['action', 'text', 'dates', 'ctz']);
    expect(url.searchParams.get('action')).toBe('TEMPLATE');
    expect(href).not.toContain('details');
    expect(href).not.toContain('1234');
  });

  it('GoogleCalendarUrl_TimedTask_PinsLocalTimeBlockWithZone', () => {
    // SPEC 6.3: local wall-clock times without `Z`, read by Google in `ctz`.
    const href = googleCalendarUrl(
      task({ title: 'Buy milk', dueTime: '09:30', durationMinutes: 60 }),
      'Europe/Paris',
    );

    expect(href).toBe(
      'https://calendar.google.com/calendar/render?action=TEMPLATE&text=Buy+milk' +
        '&dates=20261215T093000%2F20261215T103000&ctz=Europe%2FParis',
    );
  });

  it('GoogleCalendarUrl_TimedTaskWithoutDuration_Uses30Minutes', () => {
    expect(datesOf(googleCalendarUrl(task({ dueTime: '09:45' }), 'UTC'))).toBe(
      '20261215T094500/20261215T101500',
    );
  });

  it.each([
    ['ends at midnight', '23:30', 30, '2026-12-15', '20261215T233000/20261216T000000'],
    ['crosses midnight', '23:30', 90, '2026-12-15', '20261215T233000/20261216T010000'],
    ['crosses into a new year', '23:00', 120, '2026-12-31', '20261231T230000/20270101T010000'],
    ['crosses into a leap day', '22:00', 180, '2028-02-28', '20280228T220000/20280229T010000'],
    ['lasts 24 hours', '00:00', 1440, '2026-12-15', '20261215T000000/20261216T000000'],
    [
      'lasts 24 hours from late evening',
      '23:59',
      1440,
      '2026-12-15',
      '20261215T235900/20261216T235900',
    ],
    ['starts at midnight', '00:00', 15, '2026-12-15', '20261215T000000/20261215T001500'],
    ['odd duration', '08:05', 25, '2026-12-15', '20261215T080500/20261215T083000'],
    // Wall-clock arithmetic: Google applies the zone and its DST change (Europe/Paris: 02:00 → 03:00).
    ['spans a DST change', '01:30', 60, '2027-03-28', '20270328T013000/20270328T023000'],
  ])('GoogleCalendarUrl_TimedTask_%s', (_case, dueTime, durationMinutes, dueDate, dates) => {
    const href = googleCalendarUrl(task({ dueDate, dueTime, durationMinutes }), 'Europe/Paris');

    expect(datesOf(href)).toBe(dates);
  });

  it('GoogleCalendarUrl_InvalidTime_FallsBackToAllDay', () => {
    expect(datesOf(googleCalendarUrl(task({ dueTime: '9:30', durationMinutes: 60 }), 'UTC'))).toBe(
      '20261215/20261216',
    );
  });

  it('GoogleCalendarUrl_DurationWithoutTime_IsAllDay', () => {
    // Can't come from the API (SPEC 5.5), but the all-day form must not depend on it.
    expect(datesOf(googleCalendarUrl(task({ durationMinutes: 60 }), 'UTC'))).toBe(
      '20261215/20261216',
    );
  });

  it('GoogleCalendarUrl_TimedTaskWithSpecialTitle_EncodesTitleAndSendsNoNotes', () => {
    const title = 'Café & croissant + 50% / 2';
    const href =
      googleCalendarUrl(
        makeTask({
          title,
          notes: 'Private: door code 1234',
          dueDate: '2026-12-15',
          dueTime: '10:00',
          durationMinutes: 60,
        }),
        'Europe/Paris',
      ) ?? '';

    const url = new URL(href);
    expect(url.searchParams.get('text')).toBe(title);
    expect([...url.searchParams.keys()]).toEqual(['action', 'text', 'dates', 'ctz']);
    expect(href).not.toContain('1234');
  });
});
