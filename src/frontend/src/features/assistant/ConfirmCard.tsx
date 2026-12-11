import { useQueryClient } from '@tanstack/react-query';
import { useId, useState } from 'react';
import { ApiError } from '../../shared/api/errors';
import { queryKeys } from '../../shared/api/queryKeys';
import { useOnlineStatus } from '../../shared/hooks/useOnlineStatus';
import { Button } from '../../shared/ui/Button';
import { useDeleteTask } from '../tasks/hooks';
import { OFFLINE_MESSAGE } from './messages';
import styles from './AssistantPage.module.css';

interface ConfirmCardProps {
  taskId: string;
  /** Written by the server from the stored task, e.g. `Delete "Buy milk" (Groceries)?`. */
  summary: string;
  /** The card is done (deleted or cancelled); the page hides it and moves focus back to the field. */
  onClose: () => void;
  /**
   * Delete got `404`. The conversation is refetched and comes back without this card (SPEC 11.4), so the
   * page shows "This task no longer exists." itself, outside the card.
   */
  onTaskGone: () => void;
}

/**
 * The delete card (SPEC 11.6, 11.14): **Delete** calls the existing `DELETE /tasks/{id}` (which refreshes
 * tasks and lists), **Cancel** only closes the card. A `404` is passed to the page (`onTaskGone`). The
 * Delete button's accessible name is the summary without its question mark, so it holds the task title.
 */
export function ConfirmCard({ taskId, summary, onClose, onTaskGone }: ConfirmCardProps) {
  const queryClient = useQueryClient();
  const online = useOnlineStatus();
  const deleteTask = useDeleteTask();
  const [error, setError] = useState<string | null>(null);
  const summaryId = useId();
  const offlineId = useId();

  const refreshConversation = () =>
    void queryClient.invalidateQueries({ queryKey: queryKeys.assistant.conversation });

  const onDelete = () => {
    setError(null);
    deleteTask.mutate(taskId, {
      onSuccess: () => {
        refreshConversation();
        onClose();
      },
      onError: (failure) => {
        refreshConversation();
        if (failure instanceof ApiError && failure.status === 401) return;
        if (failure instanceof ApiError && failure.status === 404) {
          onTaskGone();
          return;
        }
        setError("Couldn't delete the task. Please try again.");
      },
    });
  };

  return (
    <div className={styles.card} role="group" aria-labelledby={summaryId}>
      <p id={summaryId} className={styles.cardSummary}>
        {summary}
      </p>
      {error && (
        <p role="alert" className={styles.error}>
          {error}
        </p>
      )}
      <div className={styles.cardActions}>
        <Button
          variant="danger"
          aria-label={summary.replace(/\?\s*$/, '')}
          loading={deleteTask.isPending}
          disabled={!online}
          aria-describedby={online ? undefined : offlineId}
          onClick={onDelete}
        >
          Delete
        </Button>
        <Button variant="secondary" onClick={onClose}>
          Cancel
        </Button>
      </div>
      {!online && (
        <p id={offlineId} className={styles.muted}>
          {OFFLINE_MESSAGE}
        </p>
      )}
    </div>
  );
}
