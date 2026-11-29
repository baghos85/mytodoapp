import type { ChangeEvent } from 'react';
import { formatDateOnly, formatRelativeTime, type DateOnly } from '../../shared/lib/dates';
import { focusPageHeading } from '../../shared/lib/focus';
import { Icon, type IconName } from '../../shared/ui/Icon';
import { PRIORITY_LABELS } from './messages';
import styles from './TaskRow.module.css';
import type { TaskDto, TaskPriority } from './types';

const PRIORITY_ICONS: Record<TaskPriority, IconName> = {
  low: 'priorityLow',
  medium: 'priorityMedium',
  high: 'priorityHigh',
};

/** Marks task checkboxes, so focus can move to a neighbour (keep in sync with the JSX below). */
const TOGGLE_SELECTOR = 'input[data-task-toggle]';

/**
 * The row's checkbox is about to leave the page (the task leaves the view, SPEC 6.4). Moves focus to the
 * next task's checkbox, else the previous one, else the page heading, so keyboard and screen reader
 * users keep their place (WCAG 2.4.3).
 */
function moveFocusAway(checkbox: HTMLInputElement): void {
  const scope = checkbox.closest('main') ?? document.body;
  const toggles = [...scope.querySelectorAll<HTMLInputElement>(TOGGLE_SELECTOR)];
  const index = toggles.indexOf(checkbox);
  const neighbour = toggles[index + 1] ?? toggles[index - 1];
  if (neighbour && !neighbour.disabled) neighbour.focus();
  else focusPageHeading();
}

export interface TaskRowProps {
  task: TaskDto;
  /** Flips `isCompleted` (optimistic, SPEC 6.4). */
  onToggle: (task: TaskDto) => void;
  /** Opens the task dialog. */
  onEdit: (task: TaskDto) => void;
  /** Today's date: when given, an overdue task shows "Overdue" + its due date (SPEC 5.3). */
  today?: DateOnly;
  /** Mutating controls disabled, e.g. offline (SPEC 6.5). */
  disabled?: boolean;
  /** Id of the text that explains why the controls are disabled. */
  describedBy?: string;
}

/**
 * One task (SPEC 6.3): checkbox, title (opens the dialog), notes as plain text, priority as icon + text
 * (never colour alone), list name, and the overdue or completed label.
 */
export function TaskRow({ task, onToggle, onEdit, today, disabled, describedBy }: TaskRowProps) {
  const overdue =
    today !== undefined && !task.isCompleted && task.dueDate !== null && task.dueDate < today;

  const handleToggle = (event: ChangeEvent<HTMLInputElement>) => {
    moveFocusAway(event.currentTarget);
    onToggle(task);
  };

  return (
    <li className={`${styles.row} ${task.isCompleted ? styles.done : ''}`}>
      <label className={styles.check}>
        <input
          type="checkbox"
          className={styles.checkbox}
          checked={task.isCompleted}
          onChange={handleToggle}
          disabled={disabled}
          aria-describedby={describedBy}
          data-task-toggle=""
        />
        <span className="visually-hidden">{task.title}</span>
      </label>
      <div className={styles.body}>
        <button
          type="button"
          className={styles.title}
          onClick={() => onEdit(task)}
          disabled={disabled}
          aria-haspopup="dialog"
          aria-describedby={describedBy}
        >
          {task.title}
        </button>
        {task.notes && <p className={styles.notes}>{task.notes}</p>}
        <p className={styles.meta}>
          <span className={`${styles.priority} ${styles[task.priority] ?? ''}`}>
            <Icon name={PRIORITY_ICONS[task.priority]} size={16} />
            <span className="visually-hidden">Priority: </span>
            {PRIORITY_LABELS[task.priority]}
          </span>
          <span className={styles.list}>
            <span className="visually-hidden">List: </span>
            {task.listName}
          </span>
          {overdue && task.dueDate !== null && (
            <span className={styles.overdue}>
              <Icon name="overdue" size={16} />
              Overdue · {formatDateOnly(task.dueDate)}
            </span>
          )}
          {task.isCompleted && task.completedAt && (
            <span>Completed {formatRelativeTime(task.completedAt)}</span>
          )}
        </p>
      </div>
    </li>
  );
}
