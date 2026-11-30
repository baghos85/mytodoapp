import { expect, type Page, type Request } from '@playwright/test';

/** The service worker's runtime cache for `GET /api/v1/*` (SPEC 10.8). */
export const API_CACHE_NAME = 'api-v1';

/** Whether the service worker controls `page` (its requests go through the service worker). */
function isControlled(page: Page): Promise<boolean> {
  return page.evaluate(() => navigator.serviceWorker.controller !== null);
}

/**
 * Waits until the app's service worker is active (precache done) and controls `page`. With
 * `registerType: 'prompt'` (SPEC 7.5) a new worker doesn't claim the page that registered it, so the first
 * visit is reloaded once. Only requests made after this go through the worker (and its `api-v1` cache).
 */
export async function waitForServiceWorkerControl(page: Page): Promise<void> {
  await page.evaluate(async () => {
    await navigator.serviceWorker.ready;
  });
  if (await isControlled(page)) return;
  await page.reload();
  await expect.poll(() => isControlled(page), { message: 'service worker controls the page' }).toBe(true);
}

/**
 * Counts the page's `/api/*` requests that haven't finished yet. Start it before the requests (e.g.
 * before `page.goto`); poll the returned function.
 */
export function trackPendingApiRequests(page: Page): () => number {
  const pending = new Set<Request>();
  page.on('request', (request) => {
    if (new URL(request.url()).pathname.startsWith('/api/')) pending.add(request);
  });
  const settle = (request: Request) => pending.delete(request);
  page.on('requestfinished', settle);
  page.on('requestfailed', settle);
  return () => pending.size;
}

/** Paths of the responses in the `api-v1` cache, read with `caches` in the page. */
export function cachedApiPaths(page: Page): Promise<string[]> {
  return page.evaluate(async (cacheName) => {
    if (!(await caches.has(cacheName))) return [];
    const cache = await caches.open(cacheName);
    return (await cache.keys()).map((request) => new URL(request.url).pathname);
  }, API_CACHE_NAME);
}

/** The bodies of the `api-v1` responses for this API path (any query string), read with `caches` in the page. */
export function cachedApiBodies(page: Page, path: string): Promise<string[]> {
  return page.evaluate(
    async ({ cacheName, path }) => {
      if (!(await caches.has(cacheName))) return [];
      const cache = await caches.open(cacheName);
      const requests = (await cache.keys()).filter((request) => new URL(request.url).pathname === path);
      return Promise.all(requests.map(async (request) => (await cache.match(request))?.text() ?? ''));
    },
    { cacheName: API_CACHE_NAME, path },
  );
}

/**
 * Waits until the `api-v1` cache holds a response for each of these API paths. Presence only: when a path
 * was cached before, use `cachedApiBodies` to wait for the newer response. The service worker stores
 * a response after handing it to the page, so a test waits for this before it goes offline.
 */
export async function expectApiPathsCached(page: Page, paths: readonly string[]): Promise<void> {
  await expect
    .poll(() => cachedApiPaths(page), { message: `api-v1 caches ${paths.join(', ')}` })
    .toEqual(expect.arrayContaining([...paths]));
}
