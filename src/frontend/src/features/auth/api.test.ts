import { describe, expect, it } from 'vitest';
import { meHandler, problem, stubCaches, stubFetch, testUser } from '../../test/fetchStub';
import { getMe } from './api';

describe('getMe', () => {
  it('getMe_SignedIn_ReturnsUserAndKeepsApiCache', async () => {
    stubFetch({ 'GET /auth/me': meHandler(testUser) });
    const caches = stubCaches();

    await expect(getMe()).resolves.toEqual(testUser);
    expect(caches.delete).not.toHaveBeenCalled();
  });

  it('getMe_401_ReturnsNullAndDeletesApiCacheOfPreviousUser', async () => {
    stubFetch({ 'GET /auth/me': meHandler(null) });
    const caches = stubCaches();

    await expect(getMe()).resolves.toBeNull();
    expect(caches.delete).toHaveBeenCalledWith('api-v1');
  });

  it('getMe_500_ThrowsAndKeepsApiCache', async () => {
    stubFetch({ 'GET /auth/me': () => problem(500) });
    const caches = stubCaches();

    await expect(getMe()).rejects.toMatchObject({ status: 500 });
    expect(caches.delete).not.toHaveBeenCalled();
  });
});
