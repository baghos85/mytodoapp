import { describe, expect, it } from 'vitest';
import { makeTask } from '../../test/taskApi';
import { googleCalendarUrl } from './googleCalendar';

describe('googleCalendarUrl', () => {
  it('GoogleCalendarUrl_DatedTask_PinsAllDayTemplateWithExclusiveEndDate', () => {
    // Google does not document this link (SPEC 6.3, 12.10): this test pins the exact format.
    expect(googleCalendarUrl({ title: 'Buy milk', dueDate: '2026-12-15' }, 'Europe/Paris')).toBe(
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
    const url = new URL(googleCalendarUrl({ title: 'Task', dueDate }, 'Europe/Paris') ?? '');

    expect(url.searchParams.get('dates')).toBe(dates);
  });

  it('GoogleCalendarUrl_NoDueDate_ReturnsNull', () => {
    expect(googleCalendarUrl({ title: 'Someday', dueDate: null }, 'Europe/Paris')).toBeNull();
  });

  it('GoogleCalendarUrl_InvalidDueDate_ReturnsNull', () => {
    expect(googleCalendarUrl({ title: 'Broken', dueDate: '2026-02-30' }, 'UTC')).toBeNull();
  });

  it('GoogleCalendarUrl_TitleWithSpecialCharacters_IsEncodedAndRoundTrips', () => {
    const title = 'Tea & cake #1 + 50% / café? =x';
    const href = googleCalendarUrl({ title, dueDate: '2026-12-15' }, 'America/Los_Angeles') ?? '';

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
});
