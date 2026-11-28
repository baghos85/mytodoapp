import { Navigate, Outlet, useLocation } from 'react-router';
import { useMe } from '../features/auth/hooks';
import { loginUrlFor } from '../features/auth/returnUrl';
import { Button } from '../shared/ui/Button';
import { PageFallback } from './layout/PageFallback';
import styles from './layout/PublicLayout.module.css';

/**
 * Guards the signed-in area (SPEC 6.1): asks `GET /auth/me` once; signed out → `/login?returnUrl=<path>`.
 * Cached user data (incl. the service worker's offline copy) is used as soon as it is there.
 */
export function RequireAuth() {
  const me = useMe();
  const { pathname, search, hash } = useLocation();

  if (me.data) return <Outlet />;
  if (me.data === null) return <Navigate to={loginUrlFor(`${pathname}${search}${hash}`)} replace />;
  if (me.isPending) return <PageFallback />;

  // No answer about the session (network or server error) and nothing cached.
  return (
    <main id="main-content" tabIndex={-1} className={styles.main}>
      <h1>Couldn&apos;t load your account</h1>
      <p>Check your connection and try again.</p>
      <p>
        <Button onClick={() => void me.refetch()} loading={me.isFetching}>
          Retry
        </Button>
      </p>
    </main>
  );
}
