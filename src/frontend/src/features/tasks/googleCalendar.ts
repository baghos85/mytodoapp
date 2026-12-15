import { addDays, isDateOnly, type DateOnly } from '../../shared/lib/dates';
import type { TaskDto } from './types';

/**
 * Google Calendar's event template (SPEC 6.3, ADR-037). Google does not document it; the parameters come
 * from a community reference checked against the live editor (SPEC 12.10). `render` also works on Android.
 */
const GOOGLE_CALENDAR_TEMPLATE = 'https://calendar.google.com/calendar/render';

/** `YYYY-MM-DD` → `YYYYMMDD`. */
function compactDate(value: DateOnly): string {
  return value.replaceAll('-', '');
}

/**
 * The "Add to Google Calendar" link for a saved task with a due date, or `null` without one. All-day
 * event: `dates` is the due date and the next day, because Google's end date is exclusive (RFC 5545
 * §3.6.1). `ctz` is the browser's IANA zone. Only the title and the date are sent; never the notes
 * (owner decision Q11).
 */
export function googleCalendarUrl(
  task: Pick<TaskDto, 'title' | 'dueDate'>,
  timeZone: string,
): string | null {
  if (!task.dueDate || !isDateOnly(task.dueDate)) return null;
  const params = new URLSearchParams({
    action: 'TEMPLATE',
    text: task.title,
    dates: `${compactDate(task.dueDate)}/${compactDate(addDays(task.dueDate, 1))}`,
    ctz: timeZone,
  });
  return `${GOOGLE_CALENDAR_TEMPLATE}?${params.toString()}`;
}
