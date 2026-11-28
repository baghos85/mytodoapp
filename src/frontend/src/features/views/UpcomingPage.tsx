import { useId } from 'react';
import { useTimeZone } from '../../shared/hooks/useTimeZone';
import { useToday } from '../../shared/hooks/useToday';
import { addDays } from '../../shared/lib/dates';
import { Button } from '../../shared/ui/Button';
import { Icon } from '../../shared/ui/Icon';
import { useUpcomingTasks } from '../tasks/hooks';
import { OFFLINE_TASKS_MESSAGE } from '../tasks/messages';
import { TaskDialog } from '../tasks/TaskDialog';
import { TaskList, TaskQueryState } from '../tasks/TaskList';
import { groupByDueDate, upcomingHeading } from './upcomingGroups';
import { useTaskViewControls } from './useTaskViewControls';
import styles from './Views.module.css';

/**
 * Upcoming (SPEC 6.3): open tasks due after today, across all lists, grouped by due date. "Add task"
 * opens the task dialog with the Inbox and tomorrow preselected.
 */
export function UpcomingPage() {
  const timeZone = useTimeZone();
  const today = useToday(timeZone);
  const query = useUpcomingTasks(timeZone, today);
  const { online, offlineId, dialog, rowProps } = useTaskViewControls();
  const headingIdPrefix = useId();

  return (
    <div className={styles.page}>
      <div className={styles.header}>
        <h1>Upcoming</h1>
        <Button
          aria-haspopup="dialog"
          disabled={!online}
          aria-describedby={rowProps.describedBy}
          onClick={dialog.openCreate}
        >
          <Icon name="plus" size={20} />
          Add task
        </Button>
      </div>
      {!online && (
        <p id={offlineId} className="visually-hidden">
          {OFFLINE_TASKS_MESSAGE}
        </p>
      )}
      <TaskQueryState query={query}>
        {(data) => {
          const groups = groupByDueDate(data.items);
          if (groups.length === 0) return <p className={styles.empty}>No upcoming tasks.</p>;
          return (
            <div className={styles.sections}>
              {groups.map((group) => {
                const headingId = `${headingIdPrefix}-${group.dueDate}`;
                return (
                  <section
                    key={group.dueDate}
                    className={styles.section}
                    aria-labelledby={headingId}
                  >
                    <h2 id={headingId} className={styles.sectionHeading}>
                      {upcomingHeading(group.dueDate, today)}
                    </h2>
                    <TaskList tasks={group.tasks} {...rowProps} />
                  </section>
                );
              })}
              {data.truncated && <p className={styles.notice}>Showing the first 500 tasks.</p>}
            </div>
          );
        }}
      </TaskQueryState>
      <TaskDialog
        open={dialog.open}
        task={dialog.task}
        defaultDueDate={addDays(today, 1)}
        onClose={dialog.close}
      />
    </div>
  );
}
