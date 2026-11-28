import { describe, expect, it, vi } from 'vitest';
import { queryKeys } from '../api/queryKeys';
import { createTestQueryClient } from '../../test/renderWithProviders';
import { stubCaches, testUser } from '../../test/fetchStub';
import { API_CACHE_NAME, clearClientData } from './clearClientData';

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
