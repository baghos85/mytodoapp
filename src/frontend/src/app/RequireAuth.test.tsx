import { screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { meHandler, problem, stubFetch, testUser } from '../test/fetchStub';
import { renderRoute } from '../test/renderWithProviders';

describe('RequireAuth', () => {
  it('RequireAuth_SignedOut_RedirectsToLoginWithReturnUrl', async () => {
    stubFetch({ 'GET /auth/me': meHandler(null) });
    const { router } = renderRoute('/lists/0193a1b2-0000-7000-8000-000000000001?status=open');

    expect(await screen.findByRole('heading', { level: 1, name: 'Sign in' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/login');
    expect(new URLSearchParams(router.state.location.search).get('returnUrl')).toBe(
      '/lists/0193a1b2-0000-7000-8000-000000000001?status=open',
    );
  });

  it('RequireAuth_SignedIn_RendersProtectedPage', async () => {
    stubFetch({ 'GET /auth/me': meHandler(testUser) });
    const { router } = renderRoute('/upcoming');

    expect(await screen.findByRole('heading', { level: 1, name: 'Upcoming' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/upcoming');
  });

  it('RequireAuth_MeFailsWith500_ShowsErrorWithRetry', async () => {
    const api = stubFetch({ 'GET /auth/me': () => problem(500) });
    const { user } = renderRoute('/today');

    expect(
      await screen.findByRole('heading', { level: 1, name: "Couldn't load your account" }),
    ).toBeInTheDocument();
    api.routes['GET /auth/me'] = meHandler(testUser);

    await user.click(screen.getByRole('button', { name: 'Retry' }));

    expect(await screen.findByRole('heading', { level: 1, name: 'Today' })).toBeInTheDocument();
  });
  it('RequireAuth_WhileMeLoads_RendersMainWithHeadingAsFocusTarget', async () => {
    stubFetch({ 'GET /auth/me': () => new Promise<Response>(() => undefined) });
    renderRoute('/today');

    const heading = await screen.findByRole('heading', { level: 1, name: 'Loading' });
    expect(screen.getByRole('main')).toHaveAttribute('id', 'main-content');
    expect(screen.getByRole('main')).toContainElement(heading);
  });
});

describe('RedirectIfSignedIn', () => {
  it.each(['/login', '/register'])(
    'RedirectIfSignedIn_SignedInVisits%s_RedirectsToToday',
    async (path) => {
      stubFetch({ 'GET /auth/me': meHandler(testUser) });
      const { router } = renderRoute(path);

      expect(await screen.findByRole('heading', { level: 1, name: 'Today' })).toBeInTheDocument();
      expect(router.state.location.pathname).toBe('/today');
    },
  );

  it('RedirectIfSignedIn_SignedInWithSafeReturnUrl_RedirectsThere', async () => {
    stubFetch({ 'GET /auth/me': meHandler(testUser) });
    const { router } = renderRoute('/login?returnUrl=%2Fcompleted');

    expect(await screen.findByRole('heading', { level: 1, name: 'Completed' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/completed');
  });

  it('RedirectIfSignedIn_SignedInWithExternalReturnUrl_RedirectsToToday', async () => {
    stubFetch({ 'GET /auth/me': meHandler(testUser) });
    const { router } = renderRoute('/login?returnUrl=%2F%2Fevil.example%2Ftoday');

    expect(await screen.findByRole('heading', { level: 1, name: 'Today' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/today');
  });

  it('RedirectIfSignedIn_SignedInOnRegisterWithReturnUrl_StillGoesToToday', async () => {
    stubFetch({ 'GET /auth/me': meHandler(testUser) });
    const { router } = renderRoute('/register?returnUrl=%2Fcompleted');

    expect(await screen.findByRole('heading', { level: 1, name: 'Today' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/today');
  });

  it('RedirectIfSignedIn_WhileMeLoads_RendersSignInHeadingImmediately', async () => {
    stubFetch({ 'GET /auth/me': () => new Promise<Response>(() => undefined) });
    renderRoute('/login');

    expect(await screen.findByRole('heading', { level: 1, name: 'Sign in' })).toBeInTheDocument();
  });
});
