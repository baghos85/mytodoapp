import type { QueryClient } from '@tanstack/react-query';

/** Workbox runtime cache for `GET /api/v1/*` (SPEC 10.8). Keep in sync with `cacheName` in vite.config.ts. */
export const API_CACHE_NAME = 'api-v1';

/**
 * Where the current API cache session is kept (ADR-028). Kept apart from `api-v1`, so deleting that cache
 * doesn't delete the marker. Keep both in sync with the literals in `apiCacheSessionPlugin.ts`.
 */
export const API_SESSION_CACHE_NAME = 'api-v1-session';
export const API_SESSION_MARKER_URL = '/__api-v1-session';

function newSessionId(): string {
  return `${Date.now().toString(36)}-${Math.random().toString(36).slice(2)}`;
}

/**
 * Starts a new API cache session (ADR-028): the service worker's `apiCacheSessionPlugin` won't store a
 * response for a request that started in an earlier session, and removes one it stored just before.
 */
async function startNewApiCacheSession(): Promise<void> {
  const cache = await caches.open(API_SESSION_CACHE_NAME);
  await cache.put(API_SESSION_MARKER_URL, new Response(newSessionId()));
}

/**
 * Deletes the service worker's API response cache and starts a new API cache session first, so a response
 * still on its way (the service worker's fetch isn't aborted with the page's) can't be stored again
 * afterwards (#66, ADR-028). The order matters: new session, then delete.
 *
 * Never rejects: without the Cache API (old browser, insecure context, jsdom) or with storage blocked there
 * is nothing this page can clear.
 */
export async function deleteApiCache(): Promise<void> {
  if (typeof caches === 'undefined') return;
  try {
    await startNewApiCacheSession();
  } catch {
    // Storage unavailable: still try to delete the cache below.
  }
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
