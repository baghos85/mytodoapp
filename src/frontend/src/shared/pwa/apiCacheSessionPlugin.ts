import type { RuntimeCaching } from 'workbox-build';

type WorkboxPlugin = NonNullable<NonNullable<RuntimeCaching['options']>['plugins']>[number];

/**
 * Service worker plugin for the `api-v1` runtime cache (#66, ADR-028, SPEC 7.2): a response is stored only
 * if the API cache session that was current when its request started is still current.
 *
 * Signing out (and account deletion, any `401`, signing in) starts a new session in the page
 * (`deleteApiCache()` writes a new marker, then deletes `api-v1`). Cancelling a query aborts the page's
 * fetch but not the service worker's, so Workbox can get a late `200` of the previous user after the cache
 * was deleted. This plugin then:
 * - `handlerWillStart`: remembers the session the request started in;
 * - `cacheWillUpdate`: doesn't store the response if the session changed since;
 * - `cacheDidUpdate`: removes the entry it just stored if the session changed during the write, which
 *   closes the gap between the check and `cache.put` (the page writes the marker before deleting the cache,
 *   so either the page's delete or this check sees the write).
 * If the marker can't be read, nothing is stored (privacy over offline data).
 *
 * Up to three marker reads per request. The read in `handlerWillStart` is awaited before the network fetch
 * on purpose; keep it there (don't run it in parallel with the fetch to save latency): a request sent with
 * the old cookie must record the old session, or its response could be stored under the new one.
 *
 * Workbox's `ExpirationPlugin.cacheDidUpdate` runs before ours and opens `api-v1` unconditionally, so after
 * a sign-out during the write an **empty** `api-v1` can come back. It holds no user data; this plugin only
 * makes sure the late entry isn't in it.
 *
 * Workbox writes plugins into sw.js by their source: each callback must be self-contained (only globals
 * and literals, no imports, no helpers). The literals match `API_SESSION_CACHE_NAME` and
 * `API_SESSION_MARKER_URL` in `clearClientData.ts` (checked by the tests).
 */
export const apiCacheSessionPlugin = {
  handlerWillStart: async ({ state }) => {
    // Must finish before the fetch starts (Workbox awaits this callback): see the comment above.
    if (!state) return;
    state.session = await caches
      .match('/__api-v1-session', { cacheName: 'api-v1-session' })
      .then((marker) => (marker ? marker.text() : ''))
      .catch(() => null);
  },
  cacheWillUpdate: async ({ response, state }) => {
    const current = await caches
      .match('/__api-v1-session', { cacheName: 'api-v1-session' })
      .then((marker) => (marker ? marker.text() : ''))
      .catch(() => null);
    const sameSession =
      state !== undefined && typeof state.session === 'string' && current === state.session;
    return sameSession ? response : null;
  },
  cacheDidUpdate: async ({ cacheName, request, state }) => {
    const current = await caches
      .match('/__api-v1-session', { cacheName: 'api-v1-session' })
      .then((marker) => (marker ? marker.text() : ''))
      .catch(() => null);
    const sameSession =
      state !== undefined && typeof state.session === 'string' && current === state.session;
    if (sameSession) return;
    try {
      // `has` first, so this callback doesn't create an empty `api-v1` itself (ExpirationPlugin may).
      if (!(await caches.has(cacheName))) return;
      await (await caches.open(cacheName)).delete(request);
    } catch {
      // Storage unavailable: nothing more can be removed.
    }
  },
} satisfies WorkboxPlugin;
