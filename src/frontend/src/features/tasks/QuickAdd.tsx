import { useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { ApiError } from '../../shared/api/errors';
import { queryKeys } from '../../shared/api/queryKeys';
import type { DateOnly } from '../../shared/lib/dates';
import { Button } from '../../shared/ui/Button';
import { TextField } from '../../shared/ui/TextField';
import { useToast } from '../../shared/ui/useToast';
import { isListGone, LIST_GONE_MESSAGE } from '../lists/messages';
import type { TaskListDto } from '../lists/types';
import { useCreateTask } from './hooks';
import { taskErrorMessage } from './messages';
import styles from './QuickAdd.module.css';
import { TITLE_MAX_LENGTH } from './validation';

interface QuickAddProps {
  /** Due date of the new task (`null` = none). */
  dueDate: DateOnly | null;
  label?: string;
  /** Disabled, e.g. offline (SPEC 6.5). */
  disabled?: boolean;
  /** Id of the text that explains why it is disabled. */
  describedBy?: string;
  /** Target list (the list view, SPEC 6.3); the Inbox when omitted. */
  list?: Pick<TaskListDto, 'id' | 'name'>;
}

/**
 * Inline quick add (SPEC 6.3): title + Enter creates a Medium-priority task with the given due date in
 * `list`, else in the **Inbox**. The field keeps focus and is cleared after the task was added.
 */
export function QuickAdd({
  dueDate,
  label = 'Add a task',
  disabled,
  describedBy,
  list,
}: QuickAddProps) {
  const createTask = useCreateTask();
  const queryClient = useQueryClient();
  const { showToast } = useToast();
  const [title, setTitle] = useState('');
  const [error, setError] = useState<string>();
  const [added, setAdded] = useState('');

  const handleSubmit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (disabled || createTask.isPending) return;
    const trimmed = title.trim();
    if (!trimmed) {
      setError('Enter a title.');
      return;
    }
    setError(undefined);
    setAdded('');
    createTask.mutate(
      { listId: list?.id, request: { title: trimmed, dueDate, priority: 'medium' } },
      {
        onSuccess: () => {
          setTitle('');
          setAdded(`Added "${trimmed}" to ${list ? list.name : 'the Inbox'}.`);
        },
        onError: (failure) => {
          if (list && isListGone(failure)) {
            // The list was deleted elsewhere: refetching it shows the list page's not-found state.
            showToast({ message: LIST_GONE_MESSAGE, tone: 'error' });
            void queryClient.invalidateQueries({ queryKey: queryKeys.lists.detail(list.id) });
            return;
          }
          const fieldError =
            failure instanceof ApiError && failure.status === 400
              ? failure.errors?.title?.[0]
              : undefined;
          if (fieldError) setError(fieldError);
          else if (!(failure instanceof ApiError && failure.status === 401)) {
            showToast({
              message: `Couldn't add the task. ${taskErrorMessage(failure)}`,
              tone: 'error',
            });
          }
        },
      },
    );
  };

  return (
    <form className={styles.form} noValidate onSubmit={handleSubmit} aria-label="Quick add">
      <TextField
        className={styles.field}
        label={label}
        name="title"
        autoComplete="off"
        maxLength={TITLE_MAX_LENGTH}
        value={title}
        onChange={(e) => {
          setTitle(e.target.value);
          if (error) setError(undefined);
        }}
        disabled={disabled}
        aria-describedby={describedBy}
        error={error}
      />
      <Button
        type="submit"
        className={styles.button}
        loading={createTask.isPending}
        disabled={disabled}
        aria-describedby={describedBy}
      >
        Add
      </Button>
      <p role="status" className="visually-hidden">
        {added}
      </p>
    </form>
  );
}
