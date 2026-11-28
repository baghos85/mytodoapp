import { apiFetch } from '../../shared/api/client';
import type { DeleteAccountRequest } from './types';

/** `DELETE /auth/me` (SPEC 4.4, endpoint 21): deletes the account and all its data, then signs out. */
export function deleteAccount(request: DeleteAccountRequest): Promise<void> {
  return apiFetch<undefined>('/auth/me', { method: 'DELETE', body: request });
}
