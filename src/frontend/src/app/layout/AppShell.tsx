import { useState } from 'react';
import { Outlet, useLocation } from 'react-router';
import { Dialog } from '../../shared/ui/Dialog';
import { useRouteTitle } from '../routeHandle';
import styles from './AppShell.module.css';
import { BottomNav } from './BottomNav';
import { Sidebar } from './Sidebar';
import { TopBar } from './TopBar';
import { useBreakpoint } from './useBreakpoint';

/**
 * Layout of the signed-in area (SPEC 6.2):
 * - desktop (≥ 1024 px): persistent sidebar;
 * - tablet (640–1023 px): top bar with a menu button that opens the sidebar as a drawer;
 * - mobile (< 640 px): top bar + bottom navigation.
 */
export function AppShell() {
  const breakpoint = useBreakpoint();
  const title = useRouteTitle();
  const { pathname } = useLocation();
  const [drawerOpen, setDrawerOpen] = useState(false);
  const [drawerPathname, setDrawerPathname] = useState(pathname);
  const closeDrawer = () => setDrawerOpen(false);

  // The drawer exists only at tablet width. Reset it when the viewport leaves that range, so it doesn't
  // reopen by itself on the way back (state adjusted during render, no effect needed).
  if (drawerOpen && breakpoint !== 'tablet') setDrawerOpen(false);
  // Any navigation closes it too, also one that isn't a link click (e.g. "+ New list" going to the new list).
  if (drawerPathname !== pathname) {
    setDrawerPathname(pathname);
    if (drawerOpen) setDrawerOpen(false);
  }

  return (
    <div className={`${styles.shell} ${styles[breakpoint] ?? ''}`}>
      {breakpoint === 'desktop' ? (
        <aside className={styles.sidebar}>
          <Sidebar />
        </aside>
      ) : (
        <TopBar
          title={title}
          menuOpen={drawerOpen}
          onMenuClick={breakpoint === 'tablet' ? () => setDrawerOpen(true) : undefined}
          showAccountMenu={breakpoint === 'mobile'}
        />
      )}
      {breakpoint === 'tablet' && (
        <Dialog variant="drawer" title="Menu" open={drawerOpen} onClose={closeDrawer}>
          <Sidebar onNavigate={closeDrawer} />
        </Dialog>
      )}
      <main id="main-content" tabIndex={-1} className={styles.main}>
        <Outlet />
      </main>
      {breakpoint === 'mobile' && <BottomNav />}
    </div>
  );
}
