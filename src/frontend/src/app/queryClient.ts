import {
  MutationCache,
  onlineManager,
  QueryCache,
  QueryClient,
  type QueryKey,
} from '@tanstack/react-query';
import { ApiError, isRetryableError } from '../shared/api/errors';
import { mutationKeys, queryKeys } from '../shared/api/queryKeys';

export interface QueryClientOptions {
  /**
   * Called when any query or mutation fails with `401`, except `GET /auth/me` (`401` there just means
   * "signed out") and signing in / registering (`401` there means wrong credentials). The app clears
   * cached data and goes to `/login?returnUrl=...` (see `app/session.ts`, SPEC 6.1, 10.8).
   */
  onUnauthorized?: () => void;
}

function sameKey(a: QueryKey | undefined, b: QueryKey): boolean {
  return a !== undefined && a.length === b.length && a.every((part, i) => part === b[i]);
}

function isUnauthorized(error: unknown): boolean {
  return error instanceof ApiError && error.status === 401;
}

/** QueryClient with the defaults from SPEC 10.8. */
export function createQueryClient({ onUnauthorized }: QueryClientOptions = {}): QueryClient {
  return new QueryClient({
    queryCache: new QueryCache({
      onError: (error, query) => {
        if (isUnauthorized(error) && !sameKey(query.queryKey, queryKeys.me)) onUnauthorized?.();
      },
    }),
    mutationCache: new MutationCache({
      onError: (error, _variables, _onMutateResult, mutation) => {
        const key = mutation.options.mutationKey;
        const signingIn = sameKey(key, mutationKeys.login) || sameKey(key, mutationKeys.register);
        if (isUnauthorized(error) && !signingIn) onUnauthorized?.();
      },
    }),
    defaultOptions: {
      queries: {
        staleTime: 30_000,
        refetchOnWindowFocus: true,
        // Offline requests still go out, so the service worker can answer from the `api-v1` cache.
        networkMode: 'offlineFirst',
        // One retry, only for no response / timeout / 503 (cold start). Never for 4xx. Never while the
        // browser is offline: with `offlineFirst` a retry waits (paused) until the connection is back, so
        // a page with nothing cached would stay on its skeleton instead of showing "This page isn't
        // available offline." (SPEC 6.5).
        retry: (failureCount, error) =>
          failureCount < 1 && isRetryableError(error) && onlineManager.isOnline(),
      },
      mutations: {
        // Never paused or queued while offline (SPEC 7.5, ADR-016): an offline mutation fails fast with
        // NetworkError (which also switches the UI to offline mode) instead of replaying later.
        networkMode: 'always',
        retry: false,
      },
    },
  });
}
