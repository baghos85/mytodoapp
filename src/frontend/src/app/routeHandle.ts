import { useContext } from 'react';
import { useMatches } from 'react-router';
import { PageTitleContext } from '../shared/hooks/usePageTitle';

/** Static data on a route (`handle`). `title` names the page in the top bar and `document.title`. */
export interface RouteHandle {
  title: string;
}

function isRouteHandle(value: unknown): value is RouteHandle {
  return (
    typeof value === 'object' &&
    value !== null &&
    'title' in value &&
    typeof value.title === 'string'
  );
}

/**
 * The page's own title (`usePageTitle`, e.g. a list's name) if it set one, else the title of the deepest
 * matched route that has one.
 */
export function useRouteTitle(): string | undefined {
  const { title } = useContext(PageTitleContext);
  const matches = useMatches();
  if (title) return title;
  for (let i = matches.length - 1; i >= 0; i -= 1) {
    const routeHandle = matches[i]?.handle;
    if (isRouteHandle(routeHandle)) return routeHandle.title;
  }
  return undefined;
}
