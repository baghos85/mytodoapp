import { apiFetch } from '../../shared/api/client';
import { ApiError } from '../../shared/api/errors';
import { deleteApiCache } from '../../shared/pwa/clearClientData';
import type { Credentials, CurrentUser } from './types';

/**
 * `GET /auth/me`. `401` means "signed out" and resolves with `null` (SPEC 4.4, 10.8). A `401` always
 * comes from the server (the service worker caches only `200`), so the session really ended, e.g. it
 * expired while the app was closed: the previous user's `api-v1` responses are deleted too, so they can't
 * be served offline later (SPEC 7.2).
 */
export async function getMe(signal?: AbortSignal): Promise<CurrentUser | null> {
  try {
    return await apiFetch<CurrentUser>('/auth/me', { signal });
  } catch (error) {
    if (error instanceof ApiError && error.status === 401) {
      await deleteApiCache();
      return null;
    }
    throw error;
  }
}

/** `POST /auth/login?useCookies=true`: always cookie login, never `useSessionCookies` (SPEC 4.4). */
export function login(credentials: Credentials): Promise<void> {
  return apiFetch<undefined>('/auth/login?useCookies=true', { method: 'POST', body: credentials });
}

/** `POST /auth/register`. The user is not signed in afterwards (SPEC 4.4). */
export function register(credentials: Credentials): Promise<void> {
  return apiFetch<undefined>('/auth/register', { method: 'POST', body: credentials });
}

/** `POST /auth/logout`: `204`, also when not signed in. */
export function logout(): Promise<void> {
  return apiFetch<undefined>('/auth/logout', { method: 'POST' });
}
