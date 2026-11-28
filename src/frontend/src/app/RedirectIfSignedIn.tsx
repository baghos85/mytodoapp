import { Navigate, Outlet, useSearchParams } from 'react-router';
import { useMe } from '../features/auth/hooks';
import { safeReturnUrl } from '../features/auth/returnUrl';

/**
 * Wraps `/login` and `/register` (SPEC 6.1): a signed-in user goes to `returnUrl` (if safe) or `/today`.
 * The page renders right away while `GET /auth/me` is still loading, so it never waits on the server.
 */
export function RedirectIfSignedIn() {
  const me = useMe();
  const [searchParams] = useSearchParams();

  if (me.data) {
    return <Navigate to={safeReturnUrl(searchParams.get('returnUrl')) ?? '/today'} replace />;
  }
  return <Outlet />;
}
