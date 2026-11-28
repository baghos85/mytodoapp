import type { QueryClient } from '@tanstack/react-query';
import type { DataRouter } from 'react-router';
import { loginUrlFor } from '../features/auth/returnUrl';
import { queryKeys } from '../shared/api/queryKeys';
import { clearClientData } from '../shared/pwa/clearClientData';

/** Pages that work signed out: a `401` there needs no redirect. */
const PUBLIC_PATHS = ['/login', '/register', '/privacy'];

/**
 * Global `401` handling (SPEC 6.1, 7.2, 10.8): the session expired, so the cached data of this user is
 * removed and the visitor goes to `/login?returnUrl=<current page>`.
 */
export function handleUnauthorized(
  queryClient: QueryClient,
  router: Pick<DataRouter, 'state' | 'navigate'>,
): Promise<void> {
  // Tell the route guard first, through the `me` query it observes (clear() below removes that query
  // without notifying it): it unmounts the signed-in pages at once, so their queries can't refetch, get
  // `401` again and loop while the sign-in page loads.
  queryClient.setQueryData(queryKeys.me, null);
  const cleared = clearClientData(queryClient);
  // Known now: signed out. Without this the sign-in page would ask the server again.
  queryClient.setQueryData(queryKeys.me, null);

  const { pathname, search, hash } = router.state.location;
  if (!PUBLIC_PATHS.includes(pathname)) {
    void router.navigate(loginUrlFor(`${pathname}${search}${hash}`), { replace: true });
  }
  return cleared;
}
