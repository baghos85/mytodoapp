import { useEffect, useId, useState, type FormEvent } from 'react';
import { ApiError, NetworkError } from '../../shared/api/errors';
import { useOnlineStatus } from '../../shared/hooks/useOnlineStatus';
import { DELETE_CONFLICT_MESSAGE } from '../../shared/lib/messages';
import { Button } from '../../shared/ui/Button';
import { Dialog } from '../../shared/ui/Dialog';
import formStyles from '../../shared/ui/Form.module.css';
import { TextField } from '../../shared/ui/TextField';
import { useMe } from '../auth/hooks';
import { useDeleteAccount } from './hooks';

export const DELETE_WARNING =
  "This permanently deletes your account, all your lists and all your tasks. This can't be undone.";
export const OFFLINE_DELETE_MESSAGE = 'You need a connection to delete your account.';

interface DeleteErrors {
  password?: string;
  form?: string;
}

/** `400` → at the password field ("Incorrect password."); anything else is not about the field. */
function deleteErrors(error: unknown): DeleteErrors {
  if (error instanceof ApiError && error.status === 400) {
    return { password: error.errors?.password?.[0] ?? 'Incorrect password.' };
  }
  if (error instanceof ApiError && error.status === 409) {
    return { form: DELETE_CONFLICT_MESSAGE };
  }
  if (error instanceof ApiError && error.status === 429) {
    return { form: 'Too many attempts. Please wait a minute.' };
  }
  if (error instanceof NetworkError) {
    return { form: "Couldn't reach the server. Check your connection and try again." };
  }
  return { form: 'Something went wrong. Please try again.' };
}

interface DeleteAccountDialogProps {
  open: boolean;
  onClose: () => void;
}

/**
 * Confirms account deletion with the current password (SPEC 6.3). The delete button is disabled until a
 * password is entered, while submitting and while offline.
 */
export function DeleteAccountDialog({ open, onClose }: DeleteAccountDialogProps) {
  const online = useOnlineStatus();
  const { data: user } = useMe();
  const deleteMutation = useDeleteAccount();
  const { isError, reset } = deleteMutation;
  const [password, setPassword] = useState('');
  const warningId = useId();
  const offlineId = useId();

  const errors: DeleteErrors = deleteMutation.isError ? deleteErrors(deleteMutation.error) : {};

  // Closed: drop a failed delete (error and typed password), also one that fails later. A running one is
  // kept, so reopening can't send a second.
  useEffect(() => {
    if (!open && isError) reset();
  }, [open, isError, reset]);

  const handleClose = () => {
    setPassword('');
    onClose();
  };

  const handleSubmit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (!password || !online || deleteMutation.isPending) return;
    deleteMutation.mutate({ password });
  };

  return (
    <Dialog open={open} onClose={handleClose} title="Delete your account?">
      <form
        className={formStyles.form}
        noValidate
        onSubmit={handleSubmit}
        aria-describedby={warningId}
      >
        <p id={warningId}>{DELETE_WARNING}</p>
        {!online && (
          <p id={offlineId} className={formStyles.note}>
            {OFFLINE_DELETE_MESSAGE}
          </p>
        )}
        {errors.form && (
          <p role="alert" className={formStyles.formError}>
            {errors.form}
          </p>
        )}
        {/*
          For password managers only (Chromium: "password forms should have username fields"), so they
          offer the signed-in account's password. Hidden, out of the tab order and not announced.
        */}
        <div className="visually-hidden" aria-hidden="true">
          <input
            type="email"
            name="username"
            autoComplete="username"
            value={user?.email ?? ''}
            readOnly
            tabIndex={-1}
          />
        </div>
        <TextField
          label="Password"
          type="password"
          name="password"
          autoComplete="current-password"
          required
          value={password}
          onChange={(e) => setPassword(e.target.value)}
          error={errors.password}
        />
        <div className={formStyles.actions}>
          <Button
            type="submit"
            variant="danger"
            loading={deleteMutation.isPending}
            disabled={!password || !online}
            aria-describedby={online ? undefined : offlineId}
          >
            Delete my account
          </Button>
          <Button variant="secondary" onClick={handleClose}>
            Cancel
          </Button>
        </div>
      </form>
    </Dialog>
  );
}
