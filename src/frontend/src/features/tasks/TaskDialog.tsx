import { useId, useRef, useState, type FormEvent } from 'react';
import { ApiError } from '../../shared/api/errors';
import { useOnlineStatus } from '../../shared/hooks/useOnlineStatus';
import { isDateOnly, isTimeOnly, type DateOnly } from '../../shared/lib/dates';
import { focusPageHeading } from '../../shared/lib/focus';
import { Button } from '../../shared/ui/Button';
import { Dialog } from '../../shared/ui/Dialog';
import formStyles from '../../shared/ui/Form.module.css';
import { SelectField } from '../../shared/ui/SelectField';
import { TextAreaField } from '../../shared/ui/TextAreaField';
import { TextField } from '../../shared/ui/TextField';
import { useToast } from '../../shared/ui/useToast';
import { findInbox, useLists } from '../lists/hooks';
import { GoogleCalendarLink } from './GoogleCalendarLink';
import { useCreateTask, useDeleteTask, useUpdateTask } from './hooks';
import { OFFLINE_TASKS_MESSAGE, PRIORITY_LABELS, taskErrorMessage } from './messages';
import styles from './TaskDialog.module.css';
import { DEFAULT_DURATION_MINUTES, durationOptions, formatDurationShort } from './taskTime';
import { TASK_PRIORITIES, type TaskDto, type TaskPriority } from './types';
import { NOTES_MAX_LENGTH, TITLE_MAX_LENGTH } from './validation';

/** Allowed due dates (SPEC 5.5). */
const MIN_DUE_DATE = '2000-01-01';
const MAX_DUE_DATE = '2099-12-31';

type Field = 'title' | 'notes' | 'dueDate' | 'dueTime' | 'durationMinutes' | 'priority' | 'listId';
type FormErrors = Partial<Record<Field | 'form', string>>;

const FIELDS: readonly Field[] = [
  'title',
  'notes',
  'dueDate',
  'dueTime',
  'durationMinutes',
  'priority',
  'listId',
];

/** Why Time / Duration are disabled (SPEC 6.3): a time needs a date, a duration needs a time. */
const TIME_NEEDS_DATE = 'Add a due date to set a time.';
const DURATION_NEEDS_TIME = 'Add a time to set a duration.';

function isField(key: string): key is Field {
  return (FIELDS as readonly string[]).includes(key);
}

/** Server `400` → messages at the fields (SPEC 6.3, 6.5); anything else is a form error. */
function serverErrors(error: unknown): FormErrors {
  if (error instanceof ApiError && error.status === 400 && error.errors) {
    const result: FormErrors = {};
    for (const [key, messages] of Object.entries(error.errors)) {
      const message = messages[0];
      if (!message) continue;
      if (isField(key)) result[key] ??= message;
      else result.form ??= message;
    }
    if (Object.keys(result).length > 0) return result;
  }
  return { form: taskErrorMessage(error) };
}

function validate(title: string, dueDate: string, dueTime: string): FormErrors {
  const errors: FormErrors = {};
  if (!title.trim()) errors.title = 'Enter a title.';
  if (dueDate && (!isDateOnly(dueDate) || dueDate < MIN_DUE_DATE || dueDate > MAX_DUE_DATE)) {
    errors.dueDate = 'Choose a date between 1 January 2000 and 31 December 2099.';
  }
  // Native time inputs always give `HH:mm`; a browser without one falls back to a text input.
  if (dueDate && dueTime && !isTimeOnly(dueTime)) {
    errors.dueTime = 'Enter the time as HH:mm (24-hour), e.g. 09:30.';
  }
  return errors;
}

export interface TaskDialogProps {
  open: boolean;
  onClose: () => void;
  /** The task to edit; omitted to create one. */
  task?: TaskDto;
  /** Create only: due date to start with (`null` = none). */
  defaultDueDate?: DateOnly | null;
  /** Create only: list to start with; the Inbox when omitted. */
  defaultListId?: string;
}

/**
 * Create / edit a task (SPEC 6.3): title (required), notes, a clearable native date input, priority
 * (default Medium) and list. Edit mode can delete the task after "Delete this task?" and, for a saved
 * task with a due date, offers "Add to Google Calendar". Server `400`
 * errors are shown at their field; Save is disabled while submitting and offline. Esc / Cancel close it
 * and focus returns to the element that opened it (or the page heading if that element is gone).
 */
export function TaskDialog({
  open,
  onClose,
  task,
  defaultDueDate = null,
  defaultListId,
}: TaskDialogProps) {
  const handleClose = () => {
    onClose();
    // The opener (e.g. the row of a task that was deleted or left the view) may no longer exist.
    if (!document.activeElement || document.activeElement === document.body) focusPageHeading();
  };

  return (
    <Dialog open={open} onClose={handleClose} title={task ? 'Edit task' : 'New task'}>
      {open && (
        <TaskForm
          task={task}
          defaultDueDate={defaultDueDate}
          defaultListId={defaultListId}
          onDone={onClose}
        />
      )}
    </Dialog>
  );
}

interface TaskFormProps {
  task?: TaskDto;
  defaultDueDate: DateOnly | null;
  defaultListId?: string;
  onDone: () => void;
}

/** Mounted while the dialog is open, so every opening starts from the task's current values. */
function TaskForm({ task, defaultDueDate, defaultListId, onDone }: TaskFormProps) {
  const online = useOnlineStatus();
  const lists = useLists();
  const createTask = useCreateTask();
  const updateTask = useUpdateTask();
  const deleteTask = useDeleteTask();
  const { showToast } = useToast();
  const offlineId = useId();
  const titleRef = useRef<HTMLInputElement>(null);
  const dueDateRef = useRef<HTMLInputElement>(null);
  const dueTimeRef = useRef<HTMLInputElement>(null);
  const listRef = useRef<HTMLSelectElement>(null);

  const [title, setTitle] = useState(task?.title ?? '');
  const [notes, setNotes] = useState(task?.notes ?? '');
  const [dueDate, setDueDate] = useState<string>(
    task ? (task.dueDate ?? '') : (defaultDueDate ?? ''),
  );
  const [dueTime, setDueTime] = useState(task?.dueTime ?? '');
  // The select's value: minutes as text, '' = none.
  const [duration, setDuration] = useState(
    task?.durationMinutes != null ? String(task.durationMinutes) : '',
  );
  // A browser's date or time input is empty while one of its parts is being retyped. What that hid
  // comes back when the input is complete again; the Clear buttons forget it (SPEC 6.3).
  const hiddenByDate = useRef({ dueTime: '', duration: '' });
  // The duration hidden while the time was emptied ('' = None); `null` = the time was not emptied
  // by retyping, so a new time preselects the default.
  const hiddenByTime = useRef<string | null>(null);
  const [priority, setPriority] = useState<TaskPriority>(task?.priority ?? 'medium');
  const [listId, setListId] = useState(task?.listId ?? defaultListId ?? '');
  const [errors, setErrors] = useState<FormErrors>({});
  // The last Save was blocked because the chosen list is not among the loaded lists.
  const [listWasMissing, setListWasMissing] = useState(false);
  const [confirmingDelete, setConfirmingDelete] = useState(false);

  const listItems = lists.data?.items ?? [];
  // Until the user picks one: the task's list, the given default, else the Inbox.
  const selectedListId = listId || findInbox(listItems)?.id || '';
  // `false` once a refetch shows that the chosen list was deleted on another device.
  const selectedListExists = listItems.some((list) => list.id === selectedListId);
  const saving = createTask.isPending || updateTask.isPending;

  /** Clearing the date clears time and duration (SPEC 6.3). */
  const changeDueDate = (value: string) => {
    if (!value) {
      if (dueTime) hiddenByDate.current = { dueTime, duration };
      setDueTime('');
      setDuration('');
    } else if (!dueDate) {
      setDueTime(hiddenByDate.current.dueTime);
      setDuration(hiddenByDate.current.duration);
      hiddenByDate.current = { dueTime: '', duration: '' };
    }
    setDueDate(value);
  };

  const clearDueDate = () => {
    hiddenByDate.current = { dueTime: '', duration: '' };
    hiddenByTime.current = null;
    setDueDate('');
    setDueTime('');
    setDuration('');
  };

  /** Clearing the time clears the duration; a new time without a duration preselects 30 min (SPEC 6.3). */
  const changeDueTime = (value: string) => {
    if (!value) {
      if (dueTime) hiddenByTime.current = duration;
      setDuration('');
    } else if (!dueTime) {
      setDuration(hiddenByTime.current ?? String(DEFAULT_DURATION_MINUTES));
      hiddenByTime.current = null;
    }
    setDueTime(value);
  };

  const clearDueTime = () => {
    hiddenByTime.current = null;
    setDueTime('');
    setDuration('');
  };

  const handleSubmit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (!online || saving) return;
    const clientErrors = validate(title, dueDate, dueTime);
    // Only if the lists loaded: after a failed load the list may still exist, so the server decides.
    const listMissing = lists.isSuccess && !selectedListExists;
    setErrors(clientErrors);
    setListWasMissing(listMissing);
    // The cached lists can be older than the list (created on another device), so check again.
    if (listMissing) void lists.refetch({ cancelRefetch: false });
    const firstInvalid =
      (clientErrors.title && titleRef) ||
      (clientErrors.dueDate && dueDateRef) ||
      (clientErrors.dueTime && dueTimeRef) ||
      (listMissing && listRef);
    if (firstInvalid) {
      firstInvalid.current?.focus();
      return;
    }
    if (!selectedListId) return;

    // Time and duration are always sent, also as `null`: a save never relies on "missing = keep the
    // stored value" (SPEC 4.6, endpoint 13), so what the dialog shows is what is saved.
    const time = dueDate && dueTime ? dueTime : null;
    const fields = {
      title: title.trim(),
      notes: notes.trim() ? notes : null,
      dueDate: dueDate || null,
      priority,
      dueTime: time,
      durationMinutes: time && duration ? Number(duration) : null,
    };
    const onError = (error: unknown) => setErrors(serverErrors(error));
    if (task) {
      updateTask.mutate(
        { taskId: task.id, request: { ...fields, listId: selectedListId } },
        { onSuccess: onDone, onError },
      );
    } else {
      createTask.mutate(
        { listId: selectedListId, request: fields },
        { onSuccess: onDone, onError },
      );
    }
  };

  const handleDelete = () => {
    if (!task || !online) return;
    deleteTask.mutate(task.id, {
      onSuccess: () => {
        setConfirmingDelete(false);
        onDone();
        showToast({ message: 'Task deleted.' });
      },
    });
  };

  const closeConfirmation = () => {
    // Resetting a running delete would forget it: a second one could be sent and its result be lost.
    if (!deleteTask.isPending) deleteTask.reset();
    setConfirmingDelete(false);
  };

  let listError = errors.listId;
  if (lists.isError && !lists.data) listError = "Couldn't load your lists.";
  else if (listWasMissing && !selectedListExists) listError = 'Choose another list.';
  const disabledReason = online ? undefined : offlineId;

  return (
    <>
      <form className={formStyles.form} noValidate onSubmit={handleSubmit}>
        {!online && (
          <p id={offlineId} className={formStyles.note}>
            {OFFLINE_TASKS_MESSAGE}
          </p>
        )}
        {errors.form && (
          <p role="alert" className={formStyles.formError}>
            {errors.form}
          </p>
        )}
        <TextField
          ref={titleRef}
          label="Title"
          name="title"
          required
          autoComplete="off"
          maxLength={TITLE_MAX_LENGTH}
          value={title}
          onChange={(e) => setTitle(e.target.value)}
          error={errors.title}
        />
        <TextAreaField
          label="Notes"
          name="notes"
          rows={4}
          maxLength={NOTES_MAX_LENGTH}
          value={notes}
          onChange={(e) => setNotes(e.target.value)}
          error={errors.notes}
        />
        <div className={styles.dateRow}>
          <TextField
            ref={dueDateRef}
            className={styles.dateField}
            label="Due date"
            type="date"
            name="dueDate"
            min={MIN_DUE_DATE}
            max={MAX_DUE_DATE}
            value={dueDate}
            onChange={(e) => changeDueDate(e.target.value)}
            error={errors.dueDate}
          />
          <Button
            variant="secondary"
            className={styles.clearDate}
            disabled={!dueDate}
            onClick={clearDueDate}
          >
            Clear date
          </Button>
        </div>
        <div className={styles.dateRow}>
          <TextField
            ref={dueTimeRef}
            className={styles.dateField}
            label="Time (optional)"
            type="time"
            name="dueTime"
            value={dueTime}
            onChange={(e) => changeDueTime(e.target.value)}
            disabled={!dueDate}
            hint={dueDate ? undefined : TIME_NEEDS_DATE}
            error={errors.dueTime}
          />
          <Button
            variant="secondary"
            className={styles.clearDate}
            disabled={!dueTime}
            onClick={clearDueTime}
          >
            Clear time
          </Button>
        </div>
        <SelectField
          label="Duration"
          name="durationMinutes"
          value={duration}
          onChange={(e) => setDuration(e.target.value)}
          disabled={!dueTime}
          hint={dueTime ? undefined : DURATION_NEEDS_TIME}
          error={errors.durationMinutes}
        >
          <option value="">None</option>
          {durationOptions(task?.durationMinutes ?? null).map((minutes) => (
            <option key={minutes} value={String(minutes)}>
              {formatDurationShort(minutes)}
            </option>
          ))}
        </SelectField>
        <SelectField
          label="Priority"
          name="priority"
          value={priority}
          onChange={(e) =>
            setPriority(TASK_PRIORITIES.find((value) => value === e.target.value) ?? 'medium')
          }
          error={errors.priority}
        >
          {TASK_PRIORITIES.map((value) => (
            <option key={value} value={value}>
              {PRIORITY_LABELS[value]}
            </option>
          ))}
        </SelectField>
        <SelectField
          ref={listRef}
          label="List"
          name="listId"
          value={selectedListId}
          onChange={(e) => {
            setListId(e.target.value);
            setListWasMissing(false);
          }}
          disabled={!lists.data}
          error={listError}
        >
          {lists.data ? (
            <>
              {/* Without it the select would show the first list as chosen although it isn't. */}
              {!selectedListExists && (
                <option value={selectedListId} disabled>
                  Unavailable
                </option>
              )}
              {listItems.map((list) => (
                <option key={list.id} value={list.id}>
                  {list.name}
                </option>
              ))}
            </>
          ) : (
            <option value="">{lists.isError ? 'Unavailable' : 'Loading lists…'}</option>
          )}
        </SelectField>
        <div className={formStyles.actions}>
          <Button
            type="submit"
            loading={saving}
            disabled={!online || !selectedListId}
            aria-describedby={disabledReason}
          >
            Save
          </Button>
          <Button variant="secondary" onClick={onDone}>
            Cancel
          </Button>
          {task && (
            <Button
              variant="ghost"
              className={styles.delete}
              aria-haspopup="dialog"
              disabled={!online}
              aria-describedby={disabledReason}
              onClick={() => setConfirmingDelete(true)}
            >
              Delete
            </Button>
          )}
        </div>
        {/* Built from the saved task, not from unsaved edits above (SPEC 6.3). */}
        {task && <GoogleCalendarLink task={task} />}
      </form>
      {task && (
        <Dialog open={confirmingDelete} onClose={closeConfirmation} title="Delete this task?">
          <div className={formStyles.form}>
            <p className={styles.deleteTitle}>{task.title}</p>
            {deleteTask.isError && (
              <p role="alert" className={formStyles.formError}>
                {taskErrorMessage(deleteTask.error)}
              </p>
            )}
            <div className={formStyles.actions}>
              <Button
                variant="danger"
                loading={deleteTask.isPending}
                disabled={!online}
                aria-describedby={disabledReason}
                onClick={handleDelete}
              >
                Delete
              </Button>
              <Button variant="secondary" onClick={closeConfirmation}>
                Cancel
              </Button>
            </div>
          </div>
        </Dialog>
      )}
    </>
  );
}
