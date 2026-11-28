import { useMutation, useQuery, useQueryClient, type QueryClient } from '@tanstack/react-query';
import { useCallback } from 'react';
import { useNavigate } from 'react-router';
import { mutationKeys, queryKeys } from '../../shared/api/queryKeys';
import { clearClientData, deleteApiCache } from '../../shared/pwa/clearClientData';
import { getMe, login, logout, register } from './api';
import { AutoSignInError, SessionNotStoredError } from './errors';
import type { Credentials, CurrentUser } from './types';

/** Current user: `null` when signed out, `undefined` while loading (SPEC 10.8: `retry: false`). */
export function useMe() {
  return useQuery({
    queryKey: queryKeys.me,
    queryFn: ({ signal }) => getMe(signal),
    retry: false,
  });
}

/**
 * After the server accepted the credentials: drop any API responses another user left in the service
 * worker cache (defence in depth for shared devices, SPEC 7.2), then load the new user. Observers of
 * `me` (the sign-in route guard) see the user and redirect.
 */
async function loadSignedInUser(queryClient: QueryClient): Promise<CurrentUser> {
  await deleteApiCache();
  const user = await queryClient.fetchQuery({
    queryKey: queryKeys.me,
    queryFn: ({ signal }) => getMe(signal),
    staleTime: 0,
  });
  if (!user) throw new SessionNotStoredError();
  return user;
}

/** Signs in (cookie). On success the guard on `/login` goes to `returnUrl` or `/today`. */
export function useLogin() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationKey: mutationKeys.login,
    mutationFn: async (credentials: Credentials) => {
      await login(credentials);
      return loadSignedInUser(queryClient);
    },
  });
}

/** Registers, then signs in automatically (SPEC 6.3). A failed automatic sign-in is an `AutoSignInError`. */
export function useRegister() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationKey: mutationKeys.register,
    mutationFn: async (credentials: Credentials) => {
      await register(credentials);
      try {
        await login(credentials);
      } catch (cause) {
        throw new AutoSignInError({ cause });
      }
      return loadSignedInUser(queryClient);
    },
  });
}

/** Router state for `/login` after the session ended on purpose. */
export interface LoginPageState {
  accountDeleted?: boolean;
}

/**
 * Ends the session on this device after the server signed the user out (sign-out, account deletion):
 * cancels requests still in flight, clears all cached data (`clearClientData`) and goes to `/login`.
 * `me` is set to `null` first-hand, so the sign-in page doesn't redirect back or ask the server again.
 * `api-v1` is deleted once more at the end, in case the service worker stored a response that was
 * already on its way (defence in depth, SPEC 7.2).
 */
export function useEndSession() {
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  return useCallback(
    async (state?: LoginPageState): Promise<void> => {
      await queryClient.cancelQueries();
      const cleared = clearClientData(queryClient);
      queryClient.setQueryData(queryKeys.me, null);
      void navigate('/login', { replace: true, state });
      await cleared;
      await deleteApiCache();
    },
    [queryClient, navigate],
  );
}

/** `POST /auth/logout`, then `clearClientData()` and `/login` (SPEC 6.3, 7.2). */
export function useLogout() {
  const endSession = useEndSession();
  return useMutation({
    mutationFn: logout,
    onSuccess: () => endSession(),
  });
}
