import { useQueryClient } from '@tanstack/react-query';
import { useId } from 'react';
import { useNavigate } from 'react-router';
import { queryKeys } from '../../shared/api/queryKeys';
import { useOnlineStatus } from '../../shared/hooks/useOnlineStatus';
import { focusPageHeading } from '../../shared/lib/focus';
import { DELETE_CONFLICT_MESSAGE } from '../../shared/lib/messages';
import { Button } from '../../shared/ui/Button';
import { Dialog } from '../../shared/ui/Dialog';
import formStyles from '../../shared/ui/Form.module.css';
import { useToast } from '../../shared/ui/useToast';
import { useDeleteList } from './hooks';
import {
  isDeleteConflict,
  isListGone,
  LIST_GONE_MESSAGE,
  listErrorMessage,
  OFFLINE_LISTS_MESSAGE,
} from './messages';
import type { TaskListDto } from './types';

export interface DeleteListDialogProps {
  open: boolean;
  onClose: () => void;
  list: TaskListDto;
}

/**
 * Confirms deleting a list and all its tasks (SPEC 6.3); the wording counts open and completed tasks
 * (SPEC §9 Q1, ADR-027). After deleting it goes to `/lists` (§9 Q2). The Inbox can't be deleted
 * (SPEC 5.5), so the dialog refuses it. A `404` (list gone or not owned) closes it with an error toast.
 * A `409` (changed on another device, nothing deleted) keeps it open and refetches lists and tasks, so
 * the question and the page behind it are current. If the list itself is gone, the refetch gets `404` and
 * the list page shows "not found" instead, without this dialog.
 */
export function DeleteListDialog({ open, onClose, list }: DeleteListDialogProps) {
  const navigate = useNavigate();
  const { showToast } = useToast();
  // Leave the list's page first, then the hook drops the list's queries (nothing observes them then).
  const deleteList = useDeleteList({
    onDeleted: async () => {
      onClose();
      showToast({ message: 'List deleted.' });
      await navigate('/lists');
    },
  });

  const handleClose = () => {
    // Resetting a running delete would forget it: a second one could be sent and its result be lost.
    if (!deleteList.isPending) deleteList.reset();
    onClose();
    // The opener may be gone (e.g. a menu that closed); keep focus on the page.
    if (!document.activeElement || document.activeElement === document.body) focusPageHeading();
  };

  return (
    <Dialog
      open={open}
      onClose={handleClose}
      title="Delete list"
      dismissible={!deleteList.isPending}
    >
      {open && <DeleteListConfirmation list={list} deleteList={deleteList} onDone={onClose} />}
    </Dialog>
  );
}

/**
 * SPEC 6.3: `<n>` is every task the delete removes, `openTaskCount + completedTaskCount`, as a number
 * including `0`; singular "task" only for exactly one (owner decision 2026-11-30).
 */
function deleteListQuestion(list: TaskListDto): string {
  const total = list.openTaskCount + list.completedTaskCount;
  const noun = total === 1 ? 'task' : 'tasks';
  return `Delete list '${list.name}' and its ${total} ${noun}? This can't be undone.`;
}

interface DeleteListConfirmationProps {
  list: TaskListDto;
  deleteList: ReturnType<typeof useDeleteList>;
  onDone: () => void;
}

function DeleteListConfirmation({ list, deleteList, onDone }: DeleteListConfirmationProps) {
  const online = useOnlineStatus();
  const queryClient = useQueryClient();
  const { showToast } = useToast();
  const offlineId = useId();

  if (list.isDefault) {
    return (
      <div className={formStyles.form}>
        <p>The Inbox can&apos;t be deleted.</p>
        <div className={formStyles.actions}>
          <Button variant="secondary" onClick={onDone}>
            OK
          </Button>
        </div>
      </div>
    );
  }

  const handleDelete = () => {
    if (!online || deleteList.isPending) return;
    deleteList.mutate(list.id, {
      onError: (error) => {
        if (!isListGone(error) && !isDeleteConflict(error)) return;
        if (isListGone(error)) {
          onDone();
          showToast({ message: LIST_GONE_MESSAGE, tone: 'error' });
        }
        void queryClient.invalidateQueries({ queryKey: queryKeys.lists.all });
        if (isDeleteConflict(error)) {
          void queryClient.invalidateQueries({ queryKey: queryKeys.tasks.all });
        }
      },
    });
  };

  const showError = deleteList.isError && !isListGone(deleteList.error);

  return (
    <div className={formStyles.form}>
      <p>{deleteListQuestion(list)}</p>
      {!online && (
        <p id={offlineId} className={formStyles.note}>
          {OFFLINE_LISTS_MESSAGE}
        </p>
      )}
      {showError && (
        <p role="alert" className={formStyles.formError}>
          {isDeleteConflict(deleteList.error)
            ? DELETE_CONFLICT_MESSAGE
            : listErrorMessage(deleteList.error)}
        </p>
      )}
      <div className={formStyles.actions}>
        <Button
          variant="danger"
          loading={deleteList.isPending}
          disabled={!online}
          aria-describedby={online ? undefined : offlineId}
          onClick={handleDelete}
        >
          Delete
        </Button>
        <Button variant="secondary" disabled={deleteList.isPending} onClick={onDone}>
          Cancel
        </Button>
      </div>
    </div>
  );
}
