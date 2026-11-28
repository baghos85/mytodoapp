import type { QueryClient } from '@tanstack/react-query';

/** Workbox runtime cache for `GET /api/v1/*` (SPEC 10.8). Keep in sync with `cacheName` in vite.config.ts. */
export const API_CACHE_NAME = 'api-v1';

/**
 * Deletes the service worker's API response cache. Never rejects: without the Cache API (old browser,
 * insecure context, jsdom) or with storage blocked there is nothing this page can clear.
 */
export async function deleteApiCache(): Promise<void> {
  if (typeof caches === 'undefined') return;
  try {
    await caches.delete(API_CACHE_NAME);
  } catch {
    // Storage unavailable (e.g. blocked by the browser): nothing was cached by this page either.
  }
}

/**
 * Removes everything the previous user left on this device (SPEC 7.2, 10.8): the TanStack Query cache
 * (queries and mutations) and the service worker's `api-v1` cache. Called on sign-out, account deletion
 * and any `401`.
 *
 * The in-memory cache is cleared synchronously, before the returned promise settles, so callers can
 * navigate right away; await the promise for the service worker cache.
 */
export function clearClientData(queryClient: QueryClient): Promise<void> {
  queryClient.clear();
  return deleteApiCache();
}
