import { formatTimeOnly, type TimeOnly } from '../../shared/lib/dates';

/** Preselected when a time is chosen and no duration is set yet (SPEC 6.3, owner Q2). */
export const DEFAULT_DURATION_MINUTES = 30;

/** The durations the task dialog offers (SPEC 6.3), in minutes. */
export const DURATION_CHOICES: readonly number[] = [
  15, 30, 45, 60, 90, 120, 180, 240, 360, 480, 720, 1440,
];

function split(minutes: number): { hours: number; rest: number } {
  return { hours: Math.floor(minutes / 60), rest: minutes % 60 };
}

/** Short duration for rows and the select, e.g. "30 min", "1 h", "1 h 30 min". */
export function formatDurationShort(minutes: number): string {
  const { hours, rest } = split(minutes);
  if (hours === 0) return `${rest} min`;
  return rest === 0 ? `${hours} h` : `${hours} h ${rest} min`;
}

/** Spoken duration, e.g. "30 minutes", "1 hour", "1 hour 30 minutes" (the app is English only). */
export function formatDurationLong(minutes: number): string {
  const { hours, rest } = split(minutes);
  const unit = (value: number, name: string) => `${value} ${name}${value === 1 ? '' : 's'}`;
  if (hours === 0) return unit(rest, 'minute');
  return rest === 0 ? unit(hours, 'hour') : `${unit(hours, 'hour')} ${unit(rest, 'minute')}`;
}

/** The dialog's duration options: the standard ones plus `current` if it is another value. */
export function durationOptions(current: number | null): number[] {
  if (current === null || DURATION_CHOICES.includes(current)) return [...DURATION_CHOICES];
  return [...DURATION_CHOICES, current].sort((a, b) => a - b);
}

export interface TimeLabel {
  /** Shown in the row, e.g. "9:30 AM · 1 h". */
  visible: string;
  /** Read by screen readers, e.g. "at 9:30 AM for 1 hour". */
  spoken: string;
}

/** A task's time (and duration, if given) as row text (SPEC 6.3), in the browser locale. */
export function taskTimeLabel(
  dueTime: TimeOnly,
  durationMinutes: number | null,
  locale?: string,
): TimeLabel {
  const time = formatTimeOnly(dueTime, locale);
  if (durationMinutes === null) return { visible: time, spoken: `at ${time}` };
  return {
    visible: `${time} · ${formatDurationShort(durationMinutes)}`,
    spoken: `at ${time} for ${formatDurationLong(durationMinutes)}`,
  };
}
