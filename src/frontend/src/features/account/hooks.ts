import { useMutation } from '@tanstack/react-query';
import { useEndSession } from '../auth/hooks';
import { deleteAccount } from './api';

/**
 * Deletes the account (SPEC 6.3). On `204`: `clearClientData()`, then `/login` with
 * "Your account has been deleted."
 */
export function useDeleteAccount() {
  const endSession = useEndSession();
  return useMutation({
    mutationFn: deleteAccount,
    onSuccess: () => endSession({ accountDeleted: true }),
  });
}
