import { useQueryClient } from '@tanstack/react-query';
import { useId, useRef, useState, type FormEvent } from 'react';
import { useNavigate } from 'react-router';
import { ApiError } from '../../shared/api/errors';
import { queryKeys } from '../../shared/api/queryKeys';
import { useOnlineStatus } from '../../shared/hooks/useOnlineStatus';
import { focusPageHeading } from '../../shared/lib/focus';
import { Button } from '../../shared/ui/Button';
import { Dialog } from '../../shared/ui/Dialog';
import formStyles from '../../shared/ui/Form.module.css';
import { TextField } from '../../shared/ui/TextField';
import { useToast } from '../../shared/ui/useToast';
import { useCreateList, useRenameList } from './hooks';
import {
  isListGone,
  LIST_GONE_MESSAGE,
  LIST_NAME_MAX_LENGTH,
  listConflictMessage,
  listErrorMessage,
  OFFLINE_LISTS_MESSAGE,
} from './messages';
import type { TaskListDto } from './types';

interface FormErrors {
  name?: string;
  form?: string;
}

function validate(name: string): FormErrors {
  const trimmed = name.trim();
  if (!trimmed) return { name: 'Enter a name.' };
  if (trimmed.length > LIST_NAME_MAX_LENGTH) {
    return { name: `The name can be at most ${LIST_NAME_MAX_LENGTH} characters.` };
  }
  return {};
}

/** Server errors: `409` and `400` for `name` at the field (SPEC 6.3, 6.5), anything else for the form. */
function serverErrors(error: unknown): FormErrors {
  if (error instanceof ApiError && error.status === 409)
    return { name: listConflictMessage(error) };
  if (error instanceof ApiError && error.status === 400 && error.errors) {
    const name = error.errors.name?.[0];
    if (name) return { name };
    const other = Object.values(error.errors).flat()[0];
    if (other) return { form: other };
  }
  return { form: listErrorMessage(error) };
}

export interface ListDialogProps {
  open: boolean;
  onClose: () => void;
  /** The list to rename; omitted to create one. */
  list?: TaskListDto;
}

/**
 * New / rename list dialog (SPEC 6.3): name field, required, at most 100 characters after trim. `409`s
 * (duplicate name, list limit) and `400`s are shown at the field. Save is disabled while submitting and
 * offline. After creating, it navigates to the new list. The Inbox can't be renamed (SPEC 5.5), so the
 * dialog refuses it. A `404` on rename (list gone or not owned) closes it with an error toast.
 */
export function ListDialog({ open, onClose, list }: ListDialogProps) {
  // Here, not in the form: Esc, Cancel and the close button are blocked while a request runs, so its
  // result (navigate to the new list, or the error at the field) always reaches an open dialog.
  const createList = useCreateList();
  const renameList = useRenameList();
  const saving = createList.isPending || renameList.isPending;

  const handleClose = () => {
    onClose();
    // The opener may be gone (e.g. a menu that closed); keep focus on the page.
    if (!document.activeElement || document.activeElement === document.body) focusPageHeading();
  };

  return (
    <Dialog
      open={open}
      onClose={handleClose}
      title={list ? 'Rename list' : 'New list'}
      dismissible={!saving}
    >
      {open && (
        <ListForm list={list} createList={createList} renameList={renameList} onDone={onClose} />
      )}
    </Dialog>
  );
}

interface ListFormProps {
  list?: TaskListDto;
  createList: ReturnType<typeof useCreateList>;
  renameList: ReturnType<typeof useRenameList>;
  onDone: () => void;
}

/** Mounted while the dialog is open, so every opening starts from the list's current name. */
function ListForm({ list, createList, renameList, onDone }: ListFormProps) {
  const online = useOnlineStatus();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const { showToast } = useToast();
  const offlineId = useId();
  const nameRef = useRef<HTMLInputElement>(null);

  const [name, setName] = useState(list?.name ?? '');
  const [errors, setErrors] = useState<FormErrors>({});
  const saving = createList.isPending || renameList.isPending;

  if (list?.isDefault) {
    return (
      <div className={formStyles.form}>
        <p>The Inbox can&apos;t be renamed.</p>
        <div className={formStyles.actions}>
          <Button variant="secondary" onClick={onDone}>
            OK
          </Button>
        </div>
      </div>
    );
  }

  const handleError = (error: unknown) => {
    if (list && isListGone(error)) {
      onDone();
      showToast({ message: LIST_GONE_MESSAGE, tone: 'error' });
      void queryClient.invalidateQueries({ queryKey: queryKeys.lists.all });
      return;
    }
    const next = serverErrors(error);
    setErrors(next);
    if (next.name) nameRef.current?.focus();
  };

  const handleSubmit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (!online || saving) return;
    const clientErrors = validate(name);
    setErrors(clientErrors);
    if (clientErrors.name) {
      nameRef.current?.focus();
      return;
    }

    const request = { name: name.trim() };
    if (list) {
      renameList.mutate({ listId: list.id, request }, { onSuccess: onDone, onError: handleError });
    } else {
      createList.mutate(request, {
        onSuccess: (created) => {
          onDone();
          void navigate(`/lists/${encodeURIComponent(created.id)}`);
        },
        onError: handleError,
      });
    }
  };

  return (
    <form className={formStyles.form} noValidate onSubmit={handleSubmit}>
      {!online && (
        <p id={offlineId} className={formStyles.note}>
          {OFFLINE_LISTS_MESSAGE}
        </p>
      )}
      {errors.form && (
        <p role="alert" className={formStyles.formError}>
          {errors.form}
        </p>
      )}
      <TextField
        ref={nameRef}
        label="Name"
        name="name"
        required
        autoComplete="off"
        value={name}
        onChange={(e) => setName(e.target.value)}
        error={errors.name}
      />
      <div className={formStyles.actions}>
        <Button
          type="submit"
          loading={saving}
          disabled={!online}
          aria-describedby={online ? undefined : offlineId}
        >
          Save
        </Button>
        <Button variant="secondary" disabled={saving} onClick={onDone}>
          Cancel
        </Button>
      </div>
    </form>
  );
}
