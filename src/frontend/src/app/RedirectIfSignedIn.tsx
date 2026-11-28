import { Navigate, Outlet, useLocation, useSearchParams } from 'react-router';
import { useMe } from '../features/auth/hooks';
import { safeReturnUrl } from '../features/auth/returnUrl';

/**
 * Wraps `/login` and `/register` (SPEC 6.1, 6.3): a signed-in user goes on. From `/login` that is
 * `returnUrl` (if safe) or `/today`; from `/register` always `/today`.
 * The page renders right away while `GET /auth/me` is still loading, so it never waits on the server.
 */
export function RedirectIfSignedIn() {
  const me = useMe();
  const { pathname } = useLocation();
  const [searchParams] = useSearchParams();

  if (me.data) {
    const returnUrl = pathname === '/login' ? safeReturnUrl(searchParams.get('returnUrl')) : null;
    return <Navigate to={returnUrl ?? '/today'} replace />;
  }
  return <Outlet />;
}
