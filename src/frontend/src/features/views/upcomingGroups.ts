import { addDays, formatDateOnly, type DateOnly } from '../../shared/lib/dates';
import type { TaskDto } from '../tasks/types';

/**
 * Heading for the Upcoming group of `dueDate` (SPEC 6.3): "Tomorrow", then weekday + date within the
 * next 6 days, then the full date, in the browser locale (or `locale`).
 */
export function upcomingHeading(dueDate: DateOnly, today: DateOnly, locale?: string): string {
  if (dueDate === today) return 'Today';
  if (dueDate === addDays(today, 1)) return 'Tomorrow';
  if (dueDate > today && dueDate <= addDays(today, 6)) {
    return formatDateOnly(dueDate, { weekday: 'long', month: 'long', day: 'numeric' }, locale);
  }
  return formatDateOnly(dueDate, { dateStyle: 'full' }, locale);
}

export interface TaskGroup {
  dueDate: DateOnly;
  tasks: TaskDto[];
}

/** Consecutive tasks with the same due date, in the server's order (SPEC 5.4: `dueDate` asc first). */
export function groupByDueDate(tasks: readonly TaskDto[]): TaskGroup[] {
  const groups: TaskGroup[] = [];
  for (const task of tasks) {
    if (task.dueDate === null) continue;
    const last = groups[groups.length - 1];
    if (last && last.dueDate === task.dueDate) last.tasks.push(task);
    else groups.push({ dueDate: task.dueDate, tasks: [task] });
  }
  return groups;
}
