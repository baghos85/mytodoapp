import { screen, waitFor } from '@testing-library/react';
import { beforeAll, describe, expect, it } from 'vitest';
import { meHandler, stubFetch } from '../test/fetchStub';
import { renderRoute } from '../test/renderWithProviders';

/**
 * Pages are lazy route modules. On a cold cache (first run after `npm ci`) transforming one can take
 * longer than `findBy*`'s default 1 s, so the modules are loaded up front and every page assertion
 * waits up to this long. Deterministic either way; a passing test still returns as soon as it can.
 */
const PAGE_TIMEOUT_MS = 5_000;

function findPageHeading(name: string) {
  return screen.findByRole('heading', { level: 1, name }, { timeout: PAGE_TIMEOUT_MS });
}

beforeAll(async () => {
  await Promise.all([
    import('../features/views/TodayPage'),
    import('../features/views/UpcomingPage'),
    import('../features/views/CompletedPage'),
    import('../features/lists/ListsPage'),
    import('../features/lists/ListPage'),
    import('../features/account/AccountPage'),
    import('../features/auth/LoginPage'),
    import('../features/auth/RegisterPage'),
    import('../features/privacy/PrivacyPage'),
    import('./NotFoundPage'),
  ]);
}, 30_000);

describe('routes', () => {
  it('Route_Root_RedirectsToToday', async () => {
    stubFetch({ 'GET /auth/me': meHandler() });
    const { router } = renderRoute('/');

    expect(await findPageHeading('Today')).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/today');
  });

  it.each([
    ['/today', 'Today'],
    ['/upcoming', 'Upcoming'],
    ['/completed', 'Completed'],
    ['/lists', 'Lists'],
    ['/lists/0193a1b2-0000-7000-8000-000000000001', 'List'],
    ['/account', 'Account'],
    ['/privacy', 'Privacy'],
  ])('Route_DeepLinkSignedIn_%s_RendersItsPage', async (path, heading) => {
    stubFetch({ 'GET /auth/me': meHandler() });
    renderRoute(path);

    expect(await findPageHeading(heading)).toBeInTheDocument();
    // Set in an effect, which may run after the heading is in the DOM.
    await waitFor(() => expect(document.title).toBe(`${heading} · MyTodoApp`));
  });

  it.each([
    ['/login', 'Sign in'],
    ['/register', 'Create account'],
    ['/privacy', 'Privacy'],
  ])('Route_DeepLinkSignedOut_%s_RendersItsPage', async (path, heading) => {
    stubFetch({ 'GET /auth/me': meHandler(null) });
    renderRoute(path);

    expect(await findPageHeading(heading)).toBeInTheDocument();
    // Set in an effect, which may run after the heading is in the DOM.
    await waitFor(() => expect(document.title).toBe(`${heading} · MyTodoApp`));
  });

  it('Route_UnknownPath_ShowsNotFoundWithLinkToToday', async () => {
    stubFetch({ 'GET /auth/me': meHandler() });
    const { user, router } = renderRoute('/no/such/page');

    expect(await findPageHeading('Page not found')).toBeInTheDocument();
    const link = screen.getByRole('link', { name: 'Go to Today' });
    expect(link).toHaveAttribute('href', '/today');

    await user.click(link);

    expect(await findPageHeading('Today')).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/today');
  });

  it('Route_UnknownPath_HasNoAppNavigation', async () => {
    stubFetch({ 'GET /auth/me': meHandler() });
    renderRoute('/no/such/page');

    await findPageHeading('Page not found');
    expect(screen.queryByRole('navigation')).not.toBeInTheDocument();
  });
});
