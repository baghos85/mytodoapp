import { useEffect, useMemo, useRef, useState } from 'react';
import { Outlet, useLocation } from 'react-router';
import { PageTitleContext } from '../../shared/hooks/usePageTitle';
import { focusPageHeading } from '../../shared/lib/focus';
import { OfflineBanner } from '../../shared/ui/OfflineBanner';
import { useRouteTitle } from '../routeHandle';

const APP_NAME = 'MyTodoApp';

/**
 * Wraps every page: skip link, offline banner, `document.title` (the page's own title or the route's) and
 * focus on route change.
 */
export function RootLayout() {
  const [pageTitle, setPageTitle] = useState<string>();
  const titleState = useMemo(() => ({ title: pageTitle, setTitle: setPageTitle }), [pageTitle]);
  // Outside the provider, so this is the route's static title.
  const routeTitle = useRouteTitle();
  const title = pageTitle ?? routeTitle;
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
    <PageTitleContext value={titleState}>
      <a className="skip-link" href="#main-content">
        Skip to main content
      </a>
      <OfflineBanner />
      <Outlet />
    </PageTitleContext>
  );
}
