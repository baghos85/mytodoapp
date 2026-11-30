import { describe, expect, it, vi } from 'vitest';
import { queryKeys } from '../api/queryKeys';
import { createTestQueryClient } from '../../test/renderWithProviders';
import { FakeCache } from '../../test/fakeCaches';
import { stubCaches, testUser } from '../../test/fetchStub';
import {
  API_CACHE_NAME,
  API_SESSION_CACHE_NAME,
  API_SESSION_MARKER_URL,
  clearClientData,
  deleteApiCache,
} from './clearClientData';

async function sessionMarker(caches: ReturnType<typeof stubCaches>): Promise<string | undefined> {
  return (
    await caches.match(API_SESSION_MARKER_URL, { cacheName: API_SESSION_CACHE_NAME })
  )?.text();
}

function clientWithUserData() {
  const queryClient = createTestQueryClient();
  queryClient.setQueryData(queryKeys.me, testUser);
  queryClient.setQueryData(queryKeys.lists.all, { items: [{ id: '1', name: 'Inbox' }] });
  queryClient.setQueryData(queryKeys.tasks.completed, { items: [], truncated: false });
  queryClient
    .getMutationCache()
    .build(queryClient, { mutationFn: () => Promise.resolve() })
    .execute(undefined)
    .catch(() => undefined);
  return queryClient;
}

describe('clearClientData', () => {
  it('clearClientData_WithCachedData_EmptiesQueryAndMutationCaches', async () => {
    stubCaches();
    const queryClient = clientWithUserData();

    await clearClientData(queryClient);

    expect(queryClient.getQueryCache().getAll()).toHaveLength(0);
    expect(queryClient.getMutationCache().getAll()).toHaveLength(0);
  });

  it('clearClientData_ReturnsBeforeServiceWorkerCache_QueryCacheAlreadyEmpty', () => {
    stubCaches();
    const queryClient = clientWithUserData();

    void clearClientData(queryClient);

    expect(queryClient.getQueryCache().getAll()).toHaveLength(0);
  });

  it('clearClientData_Always_DeletesServiceWorkerApiCache', async () => {
    const caches = stubCaches();

    await clearClientData(createTestQueryClient());

    expect(API_CACHE_NAME).toBe('api-v1');
    expect(caches.delete).toHaveBeenCalledWith('api-v1');
  });

  it('deleteApiCache_Always_StartsNewSessionBeforeDeletingApiCache', async () => {
    const caches = stubCaches();
    const order: string[] = [];
    caches.open.mockImplementation(async (name) => {
      order.push(`open ${name}`);
      const cache = new FakeCache();
      cache.put.mockImplementation(async () => {
        order.push('put marker');
      });
      return cache;
    });
    caches.delete.mockImplementation(async (name) => {
      order.push(`delete ${name}`);
      return true;
    });

    await deleteApiCache();

    expect(order).toEqual(['open api-v1-session', 'put marker', 'delete api-v1']);
  });

  it('deleteApiCache_EachCall_WritesADifferentSession', async () => {
    const caches = stubCaches();

    await deleteApiCache();
    const first = await sessionMarker(caches);
    await deleteApiCache();
    const second = await sessionMarker(caches);

    expect(first).toBeTruthy();
    expect(second).toBeTruthy();
    expect(second).not.toBe(first);
  });

  it('deleteApiCache_SessionWriteRejects_StillDeletesApiCache', async () => {
    const caches = stubCaches();
    caches.open.mockRejectedValue(new DOMException('Blocked', 'SecurityError'));

    await expect(deleteApiCache()).resolves.toBeUndefined();
    expect(caches.delete).toHaveBeenCalledWith('api-v1');
  });

  it('clearClientData_NoCacheApi_StillClearsQueryCache', async () => {
    vi.stubGlobal('caches', undefined);
    const queryClient = clientWithUserData();

    await expect(clearClientData(queryClient)).resolves.toBeUndefined();
    expect(queryClient.getQueryCache().getAll()).toHaveLength(0);
  });

  it('clearClientData_CacheDeleteRejects_ResolvesAnyway', async () => {
    const caches = stubCaches();
    caches.delete.mockRejectedValue(new DOMException('Blocked', 'SecurityError'));
    const queryClient = clientWithUserData();

    await expect(clearClientData(queryClient)).resolves.toBeUndefined();
    expect(queryClient.getQueryCache().getAll()).toHaveLength(0);
  });
});
