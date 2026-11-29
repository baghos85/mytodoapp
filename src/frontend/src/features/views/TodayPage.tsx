import { useId } from 'react';
import { useTimeZone } from '../../shared/hooks/useTimeZone';
import { useToday } from '../../shared/hooks/useToday';
import { Icon } from '../../shared/ui/Icon';
import { useTodayTasks } from '../tasks/hooks';
import { OFFLINE_TASKS_MESSAGE } from '../tasks/messages';
import { QuickAdd } from '../tasks/QuickAdd';
import { TaskDialog } from '../tasks/TaskDialog';
import { TaskList, TaskQueryState } from '../tasks/TaskList';
import { useTaskViewControls } from './useTaskViewControls';
import styles from './Views.module.css';

export const TODAY_EMPTY_MESSAGE = 'Nothing due today. Enjoy your day!';

/**
 * Today (SPEC 6.3): open tasks due today or earlier, across all lists. Overdue tasks (due before today in
 * the browser's time zone, SPEC 5.3) come first in their own section. Quick add creates a task in the
 * Inbox due today.
 */
export function TodayPage() {
  const timeZone = useTimeZone();
  const today = useToday(timeZone);
  const query = useTodayTasks(timeZone, today);
  const { online, offlineId, dialog, rowProps } = useTaskViewControls();
  const overdueHeadingId = useId();
  const todayHeadingId = useId();

  return (
    <div className={styles.page}>
      <h1>Today</h1>
      {!online && (
        <p id={offlineId} className="visually-hidden">
          {OFFLINE_TASKS_MESSAGE}
        </p>
      )}
      <QuickAdd
        dueDate={today}
        label="Add a task for today"
        disabled={!online}
        describedBy={rowProps.describedBy}
      />
      <TaskQueryState query={query}>
        {(data) => {
          if (data.items.length === 0) return <p className={styles.empty}>{TODAY_EMPTY_MESSAGE}</p>;
          const isOverdue = (dueDate: string | null) => dueDate !== null && dueDate < today;
          const overdue = data.items.filter((task) => isOverdue(task.dueDate));
          const dueToday = data.items.filter((task) => !isOverdue(task.dueDate));
          return (
            <div className={styles.sections}>
              {overdue.length > 0 && (
                <section className={styles.section} aria-labelledby={overdueHeadingId}>
                  <h2
                    id={overdueHeadingId}
                    className={`${styles.sectionHeading} ${styles.overdueHeading}`}
                  >
                    <Icon name="overdue" size={20} />
                    Overdue
                  </h2>
                  <TaskList tasks={overdue} today={today} {...rowProps} />
                </section>
              )}
              <section className={styles.section} aria-labelledby={todayHeadingId}>
                <h2 id={todayHeadingId} className={styles.sectionHeading}>
                  Today
                </h2>
                {dueToday.length > 0 ? (
                  <TaskList tasks={dueToday} today={today} {...rowProps} />
                ) : (
                  <p className={styles.empty}>{TODAY_EMPTY_MESSAGE}</p>
                )}
              </section>
              {data.truncated && <p className={styles.notice}>Showing the first 500 tasks.</p>}
            </div>
          );
        }}
      </TaskQueryState>
      <TaskDialog open={dialog.open} task={dialog.task} onClose={dialog.close} />
    </div>
  );
}
