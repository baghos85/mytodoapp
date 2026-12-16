import {
  addDays,
  isDateOnly,
  isTimeOnly,
  type DateOnly,
  type TimeOnly,
} from '../../shared/lib/dates';
import { DEFAULT_DURATION_MINUTES } from './taskTime';
import type { TaskDto } from './types';

/**
 * Google Calendar's event template (SPEC 6.3, ADR-037). Google does not document it; the parameters come
 * from a community reference checked against the live editor (SPEC 12.10). `render` also works on Android.
 */
const GOOGLE_CALENDAR_TEMPLATE = 'https://calendar.google.com/calendar/render';

const MINUTES_PER_DAY = 24 * 60;

/** The longest duration the API accepts (SPEC 5.5). */
const MAX_DURATION_MINUTES = MINUTES_PER_DAY;

/** `YYYY-MM-DD` → `YYYYMMDD`. */
function compactDate(value: DateOnly): string {
  return value.replaceAll('-', '');
}

function pad(value: number): string {
  return String(value).padStart(2, '0');
}

/** All-day: the due date and the next day, because Google's end date is exclusive (RFC 5545 §3.6.1). */
function allDayDates(dueDate: DateOnly): string {
  return `${compactDate(dueDate)}/${compactDate(addDays(dueDate, 1))}`;
}

/**
 * Timed: local wall-clock `YYYYMMDDTHHmmss` pairs without `Z`, which Google reads in `ctz`. The end is
 * start + duration on the wall clock (Google handles DST); past midnight it moves to the next date.
 */
function timedDates(dueDate: DateOnly, dueTime: TimeOnly, durationMinutes: number): string {
  // `dueTime` is checked `HH:mm` (isTimeOnly), so both slices are digits.
  const start = Number(dueTime.slice(0, 2)) * 60 + Number(dueTime.slice(3, 5));
  const end = start + durationMinutes;
  const endDate = addDays(dueDate, Math.floor(end / MINUTES_PER_DAY));
  const endOfDay = end % MINUTES_PER_DAY;
  const stamp = (date: DateOnly, minuteOfDay: number) =>
    `${compactDate(date)}T${pad(Math.floor(minuteOfDay / 60))}${pad(minuteOfDay % 60)}00`;
  return `${stamp(dueDate, start)}/${stamp(endDate, endOfDay)}`;
}

/** The task's duration, or 30 minutes when it has none (owner decision Q2) or an impossible one. */
function durationOrDefault(durationMinutes: number | null): number {
  return durationMinutes !== null &&
    Number.isInteger(durationMinutes) &&
    durationMinutes > 0 &&
    durationMinutes <= MAX_DURATION_MINUTES
    ? durationMinutes
    : DEFAULT_DURATION_MINUTES;
}

/**
 * The "Add to Google Calendar" link for a saved task with a due date, or `null` without one. With a
 * `dueTime` it is a time block of `durationMinutes` (30 without one); otherwise an all-day event. `ctz`
 * is the browser's IANA zone. Only the title, date and time are sent; never the notes (owner decision Q11).
 */
export function googleCalendarUrl(
  task: Pick<TaskDto, 'title' | 'dueDate' | 'dueTime' | 'durationMinutes'>,
  timeZone: string,
): string | null {
  if (!task.dueDate || !isDateOnly(task.dueDate)) return null;
  const dates =
    task.dueTime && isTimeOnly(task.dueTime)
      ? timedDates(task.dueDate, task.dueTime, durationOrDefault(task.durationMinutes))
      : allDayDates(task.dueDate);
  const params = new URLSearchParams({
    action: 'TEMPLATE',
    text: task.title,
    dates,
    ctz: timeZone,
  });
  return `${GOOGLE_CALENDAR_TEMPLATE}?${params.toString()}`;
}
