import { useId } from 'react';
import { useTimeZone } from '../../shared/hooks/useTimeZone';
import { googleCalendarUrl } from './googleCalendar';
import styles from './GoogleCalendarLink.module.css';
import type { TaskDto } from './types';

export interface GoogleCalendarLinkProps {
  /** The **saved** task: unsaved edits in the dialog are not used (SPEC 6.3). */
  task: Pick<TaskDto, 'title' | 'dueDate' | 'dueTime' | 'durationMinutes'>;
}

/**
 * "Add to Google Calendar" (SPEC 6.3, ADR-037): opens Google Calendar in a new tab with a time block for
 * a task with a time, or an all-day event for its due date. Nothing is shown for a task without a due
 * date. It stays enabled offline, because it changes none of our data (the new tab simply fails to load).
 */
export function GoogleCalendarLink({ task }: GoogleCalendarLinkProps) {
  const timeZone = useTimeZone();
  const helpId = useId();
  const href = googleCalendarUrl(task, timeZone);
  if (!href) return null;

  return (
    <div className={styles.calendar}>
      <a
        className={styles.link}
        href={href}
        target="_blank"
        rel="noopener noreferrer"
        // One name for the whole link: the visible text first (WCAG 2.5.3), then the new-tab warning.
        aria-label="Add to Google Calendar (opens in a new tab)"
        aria-describedby={helpId}
      >
        Add to Google Calendar
      </a>
      <p id={helpId} className={styles.help}>
        Adds a copy to Google Calendar. Later changes to this task don&rsquo;t update it.
      </p>
    </div>
  );
}
