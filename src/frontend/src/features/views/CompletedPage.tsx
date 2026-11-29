import { useCompletedTasks } from '../tasks/hooks';
import { OFFLINE_TASKS_MESSAGE } from '../tasks/messages';
import { TaskDialog } from '../tasks/TaskDialog';
import { TaskList, TaskQueryState } from '../tasks/TaskList';
import { useTaskViewControls } from './useTaskViewControls';
import styles from './Views.module.css';

export const TRUNCATED_COMPLETED_MESSAGE = 'Showing the 500 most recently completed tasks.';

/**
 * Completed (SPEC 6.3): done tasks across all lists, most recently completed first, checked and struck
 * through with "Completed <relative time>". Unchecking a task un-completes it.
 */
export function CompletedPage() {
  const query = useCompletedTasks();
  const { online, offlineId, dialog, rowProps } = useTaskViewControls();

  return (
    <div className={styles.page}>
      <h1>Completed</h1>
      {!online && (
        <p id={offlineId} className="visually-hidden">
          {OFFLINE_TASKS_MESSAGE}
        </p>
      )}
      <TaskQueryState query={query}>
        {(data) =>
          data.items.length === 0 ? (
            <p className={styles.empty}>No completed tasks yet.</p>
          ) : (
            <div className={styles.section}>
              {data.truncated && <p className={styles.notice}>{TRUNCATED_COMPLETED_MESSAGE}</p>}
              <TaskList tasks={data.items} {...rowProps} />
            </div>
          )
        }
      </TaskQueryState>
      <TaskDialog open={dialog.open} task={dialog.task} onClose={dialog.close} />
    </div>
  );
}
