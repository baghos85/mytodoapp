import { onlineManager } from '@tanstack/react-query';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError, NetworkError } from '../shared/api/errors';
import { mutationKeys, queryKeys } from '../shared/api/queryKeys';
import { createQueryClient } from './queryClient';

afterEach(() => {
  onlineManager.setOnline(true);
});

describe('createQueryClient', () => {
  it('createQueryClient_Defaults_MatchSpec', () => {
    const { queries, mutations } = createQueryClient().getDefaultOptions();

    expect(queries).toMatchObject({
      staleTime: 30_000,
      refetchOnWindowFocus: true,
      networkMode: 'offlineFirst',
    });
    expect(mutations).toMatchObject({ networkMode: 'always', retry: false });
  });

  it('createQueryClient_MutationWhileOffline_RejectsInsteadOfPausing', async () => {
    onlineManager.setOnline(false);
    const client = createQueryClient();
    const mutationFn = vi.fn(() => Promise.reject(new NetworkError('network')));

    const outcome = client
      .getMutationCache()
      .build(client, { mutationFn })
      .execute(undefined)
      .catch((e: unknown) => e);

    await expect(outcome).resolves.toBeInstanceOf(NetworkError);
    expect(mutationFn).toHaveBeenCalledTimes(1);
    expect(client.getMutationCache().getAll()[0]?.state.isPaused).toBe(false);
  });

  it.each([
    ['NetworkError', new NetworkError('network'), true],
    ['503', new ApiError(503), true],
    ['400', new ApiError(400), false],
  ])('createQueryClient_QueryRetry_%s_RetriesOnlyWhenRetryable', (_name, error, expected) => {
    const { queries } = createQueryClient().getDefaultOptions();
    const retry = queries?.retry;
    if (typeof retry !== 'function') throw new Error('retry should be a function');

    expect(retry(0, error)).toBe(expected);
    expect(retry(1, error)).toBe(false);
  });
});

describe('createQueryClient offline', () => {
  it('createQueryClient_QueryRetryWhileOffline_DoesNotRetry', () => {
    onlineManager.setOnline(false);
    const { queries } = createQueryClient().getDefaultOptions();
    const retry = queries?.retry;
    if (typeof retry !== 'function') throw new Error('retry should be a function');

    expect(retry(0, new NetworkError('network'))).toBe(false);
  });

  it('createQueryClient_NeverCachedQueryFailsOffline_ErrorsInsteadOfStayingPaused', async () => {
    onlineManager.setOnline(false);
    const client = createQueryClient();
    const queryFn = vi.fn(() => Promise.reject(new NetworkError('network')));

    // Uses the default retry; a paused retry would never settle (the test would time out).
    const outcome = client.fetchQuery({ queryKey: ['offline'], queryFn }).catch((e: unknown) => e);

    await expect(outcome).resolves.toBeInstanceOf(NetworkError);
    expect(queryFn).toHaveBeenCalledTimes(1);
    const query = client.getQueryCache().find({ queryKey: ['offline'] });
    expect(query?.state.status).toBe('error');
    expect(query?.state.fetchStatus).toBe('idle');
  });
});

describe('createQueryClient 401 handling', () => {
  function failingQuery(key: readonly unknown[], error: Error) {
    const onUnauthorized = vi.fn();
    const client = createQueryClient({ onUnauthorized });
    const outcome = client
      .fetchQuery({ queryKey: key, queryFn: () => Promise.reject(error), retry: false })
      .catch(() => undefined);
    return { onUnauthorized, outcome };
  }

  function failingMutation(key: readonly unknown[] | undefined, error: Error) {
    const onUnauthorized = vi.fn();
    const client = createQueryClient({ onUnauthorized });
    const outcome = client
      .getMutationCache()
      .build(client, { mutationKey: key, mutationFn: () => Promise.reject(error) })
      .execute(undefined)
      .catch(() => undefined);
    return { onUnauthorized, outcome };
  }

  it('createQueryClient_Query401_CallsOnUnauthorized', async () => {
    const { onUnauthorized, outcome } = failingQuery(queryKeys.lists.all, new ApiError(401));
    await outcome;

    expect(onUnauthorized).toHaveBeenCalledTimes(1);
  });

  it('createQueryClient_Me401_DoesNotCallOnUnauthorized', async () => {
    const { onUnauthorized, outcome } = failingQuery(queryKeys.me, new ApiError(401));
    await outcome;

    expect(onUnauthorized).not.toHaveBeenCalled();
  });

  it('createQueryClient_QueryOtherError_DoesNotCallOnUnauthorized', async () => {
    const { onUnauthorized, outcome } = failingQuery(queryKeys.lists.all, new ApiError(404));
    await outcome;

    expect(onUnauthorized).not.toHaveBeenCalled();
  });

  it('createQueryClient_Mutation401_CallsOnUnauthorized', async () => {
    const { onUnauthorized, outcome } = failingMutation(undefined, new ApiError(401));
    await outcome;

    expect(onUnauthorized).toHaveBeenCalledTimes(1);
  });

  it.each([
    ['login', mutationKeys.login],
    ['register', mutationKeys.register],
  ])('createQueryClient_%sMutation401_DoesNotCallOnUnauthorized', async (_name, key) => {
    const { onUnauthorized, outcome } = failingMutation(key, new ApiError(401));
    await outcome;

    expect(onUnauthorized).not.toHaveBeenCalled();
  });
});
