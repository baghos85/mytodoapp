import { createContext, useContext, useEffect } from 'react';

interface PageTitleState {
  /** Title a page set for itself, e.g. a list's name; overrides the route's static title. */
  title: string | undefined;
  setTitle: (title: string | undefined) => void;
}

/** Provided by `RootLayout`; read through `useRouteTitle()` (top bar, `document.title`). */
export const PageTitleContext = createContext<PageTitleState>({
  title: undefined,
  setTitle: () => undefined,
});

/**
 * Names the current page after its data (e.g. `/lists/:listId` → the list's name) instead of the route's
 * static `handle.title`. `undefined` (still loading) keeps the route's title. Reset when the page unmounts.
 */
export function usePageTitle(title: string | undefined): void {
  const { setTitle } = useContext(PageTitleContext);
  useEffect(() => {
    setTitle(title);
    return () => setTitle(undefined);
  }, [setTitle, title]);
}
