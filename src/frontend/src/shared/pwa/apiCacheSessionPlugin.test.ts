import { beforeEach, describe, expect, it } from 'vitest';
import { stubCaches } from '../../test/fetchStub';
import type { FakeCaches } from '../../test/fakeCaches';
import { apiCacheSessionPlugin } from './apiCacheSessionPlugin';
import {
  API_CACHE_NAME,
  API_SESSION_CACHE_NAME,
  API_SESSION_MARKER_URL,
  deleteApiCache,
} from './clearClientData';

type Plugin = typeof apiCacheSessionPlugin;

/**
 * The plugin as sw.js gets it: Workbox writes each callback into the service worker by its source, so the
 * tests run callbacks rebuilt from `String(fn)`. Anything they use from outside (an import, a helper)
 * would fail here as it would in the service worker.
 */
function fromSource<K extends keyof Plugin>(name: K): Plugin[K] {
  return new Function(`return (${String(apiCacheSessionPlugin[name])});`)() as Plugin[K];
}

const handlerWillStart = fromSource('handlerWillStart');
const cacheWillUpdate = fromSource('cacheWillUpdate');
const cacheDidUpdate = fromSource('cacheDidUpdate');

const event = {} as Parameters<Plugin['cacheWillUpdate']>[0]['event'];
const API_URL = 'http://localhost/api/v1/tasks/today?tz=Europe%2FParis&date=2026-11-30';

/**
 * Plays Workbox's part for one `GET` through NetworkFirst: start, network answer, cache check, `cache.put`,
 * after-write callback. `beforeCheck` / `beforePut` run where a sign-out can happen in between.
 */
async function handleRequest(steps: {
  beforeCheck?: () => Promise<void>;
  beforePut?: () => Promise<void>;
}): Promise<'stored' | 'refused'> {
  const request = new Request(API_URL);
  const state: Record<string, unknown> = {};
  await handlerWillStart({ request, event, state });
  await steps.beforeCheck?.();
  const response = new Response('{"items":[]}', { status: 200 });
  const toCache = await cacheWillUpdate({ request, response, event, state });
  if (!toCache) return 'refused';
  await steps.beforePut?.();
  const cache = await caches.open(API_CACHE_NAME);
  await cache.put(request, toCache);
  await cacheDidUpdate({ cacheName: API_CACHE_NAME, request, newResponse: toCache, event, state });
  return 'stored';
}

function apiCachePaths(fake: FakeCaches): string[] {
  return fake.stores.get(API_CACHE_NAME)?.paths() ?? [];
}

describe('apiCacheSessionPlugin', () => {
  let fake: FakeCaches;

  beforeEach(() => {
    fake = stubCaches();
  });

  it('Plugin_MarkerLiterals_MatchThePageConstants', () => {
    for (const name of ['handlerWillStart', 'cacheWillUpdate', 'cacheDidUpdate'] as const) {
      const source = String(apiCacheSessionPlugin[name]);
      expect(source).toContain(JSON.stringify(API_SESSION_CACHE_NAME).slice(1, -1));
      expect(source).toContain(JSON.stringify(API_SESSION_MARKER_URL).slice(1, -1));
    }
  });

  it('Request_NoMarkerYet_IsStored', async () => {
    await expect(handleRequest({})).resolves.toBe('stored');

    expect(apiCachePaths(fake)).toEqual(['/api/v1/tasks/today?tz=Europe%2FParis&date=2026-11-30']);
  });

  it('Request_SameSessionThroughout_IsStored', async () => {
    await deleteApiCache();

    await expect(handleRequest({})).resolves.toBe('stored');

    expect(apiCachePaths(fake)).toHaveLength(1);
  });

  it('Request_SignedOutBeforeResponseArrives_IsNotStored', async () => {
    await expect(handleRequest({ beforeCheck: deleteApiCache })).resolves.toBe('refused');

    expect(fake.stores.has(API_CACHE_NAME)).toBe(false);
  });

  it('Request_SignedOutBetweenCheckAndWrite_EntryIsRemovedAfterWrite', async () => {
    await expect(handleRequest({ beforePut: deleteApiCache })).resolves.toBe('stored');

    expect(apiCachePaths(fake)).toEqual([]);
  });

  it('Request_StartedAfterSignOut_IsStored', async () => {
    await deleteApiCache();
    await deleteApiCache();

    await expect(handleRequest({})).resolves.toBe('stored');

    expect(apiCachePaths(fake)).toHaveLength(1);
  });

  it('CacheDidUpdate_SessionChangedAndApiCacheGone_DoesNotCreateIt', async () => {
    const request = new Request(API_URL);
    const state: Record<string, unknown> = {};
    await handlerWillStart({ request, event, state });
    await deleteApiCache();

    await cacheDidUpdate({
      cacheName: API_CACHE_NAME,
      request,
      newResponse: new Response('{}'),
      event,
      state,
    });

    expect(fake.stores.has(API_CACHE_NAME)).toBe(false);
  });

  it('Request_MarkerUnreadable_IsNotStored', async () => {
    fake.match.mockRejectedValue(new DOMException('Blocked', 'SecurityError'));

    await expect(handleRequest({})).resolves.toBe('refused');

    expect(fake.stores.has(API_CACHE_NAME)).toBe(false);
  });

  it('CacheWillUpdate_NoStateFromStart_IsNotStored', async () => {
    const request = new Request(API_URL);
    const response = new Response('{}');

    await expect(cacheWillUpdate({ request, response, event })).resolves.toBeNull();
  });
});
