import { useEffect, useRef } from 'react';
import { Outlet, useLocation } from 'react-router';
import { focusPageHeading } from '../../shared/lib/focus';
import { OfflineBanner } from '../../shared/ui/OfflineBanner';
import { useRouteTitle } from '../routeHandle';

const APP_NAME = 'MyTodoApp';

/** Wraps every page: skip link, offline banner, `document.title` and focus on route change. */
export function RootLayout() {
  const title = useRouteTitle();
  const { pathname } = useLocation();
  const previousPathname = useRef(pathname);

  useEffect(() => {
    document.title = title ? `${title} · ${APP_NAME}` : APP_NAME;
  }, [title]);

  useEffect(() => {
    // Not on the first load: the browser starts at the top of the document, as for any page.
    if (previousPathname.current === pathname) return;
    previousPathname.current = pathname;
    // Moves focus to the new page (SPEC 7.3, WCAG 2.4.3): users start at its heading, not on the link.
    focusPageHeading();
  }, [pathname]);

  return (
    <>
      <a className="skip-link" href="#main-content">
        Skip to main content
      </a>
      <OfflineBanner />
      <Outlet />
    </>
  );
}
