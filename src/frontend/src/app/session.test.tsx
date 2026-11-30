import { act, screen, waitFor } from '@testing-library/react';
import { Route, Routes } from 'react-router';
import { describe, expect, it, vi } from 'vitest';
import { apiFetch } from '../shared/api/client';
import { queryKeys } from '../shared/api/queryKeys';
import { meHandler, problem, stubCaches, stubFetch, testUser } from '../test/fetchStub';
import { createTestQueryClient, renderApp, renderWithProviders } from '../test/renderWithProviders';
import { RequireAuth } from './RequireAuth';
import { handleUnauthorized } from './session';

describe('global 401 handling', () => {
  it('handleUnauthorized_QueryGets401_ClearsDataAndRedirectsToLoginWithReturnUrl', async () => {
    const api = stubFetch({
      'GET /auth/me': meHandler(),
      'GET /task-lists': () => problem(401),
    });
    const caches = stubCaches();
    const { router, queryClient } = renderApp('/lists?sort=name');
    await screen.findByRole('heading', { level: 1, name: 'Lists' });
    queryClient.setQueryData(queryKeys.tasks.completed, { items: [], truncated: false });
    // The session expires on the server.
    api.routes['GET /auth/me'] = meHandler(null);

    await queryClient
      .fetchQuery({
        queryKey: queryKeys.lists.all,
        queryFn: () => apiFetch('/task-lists'),
      })
      .catch(() => undefined);

    expect(await screen.findByRole('heading', { level: 1, name: 'Sign in' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/login');
    expect(router.state.location.search).toBe(
      `?returnUrl=${encodeURIComponent('/lists?sort=name')}`,
    );
    expect(caches.delete).toHaveBeenCalledWith('api-v1');
    // A new API cache session, so late service worker writes of this session aren't kept (#66).
    expect(caches.open).toHaveBeenCalledWith('api-v1-session');
    // Nothing of the previous user is left: only "signed out".
    const cached = queryClient.getQueryCache().getAll();
    expect(cached.map((q) => q.queryKey)).toEqual([queryKeys.me]);
    expect(queryClient.getQueryData(queryKeys.me)).toBeNull();
    expect(screen.queryByText(testUser.email)).not.toBeInTheDocument();
  });

  it('handleUnauthorized_AfterRedirect_SignInPageKnowsSignedOutWithoutAskingAgain', async () => {
    const api = stubFetch({
      'GET /auth/me': meHandler(),
      'GET /task-lists': () => problem(401),
    });
    stubCaches();
    const { router, queryClient } = renderApp('/upcoming');
    await screen.findByRole('heading', { level: 1, name: 'Upcoming' });
    api.routes['GET /auth/me'] = meHandler(null);
    await queryClient
      .fetchQuery({ queryKey: queryKeys.lists.all, queryFn: () => apiFetch('/task-lists') })
      .catch(() => undefined);
    await screen.findByRole('heading', { level: 1, name: 'Sign in' });

    expect(router.state.location.search).toBe('?returnUrl=%2Fupcoming');
    expect(api.callsTo('GET /auth/me')).toHaveLength(1);
  });

  it('handleUnauthorized_OnPublicPage_StaysThere', async () => {
    stubFetch({
      'GET /auth/me': meHandler(null),
      'GET /task-lists': () => problem(401),
    });
    stubCaches();
    const { router, queryClient } = renderApp('/privacy');
    await screen.findByRole('heading', { level: 1, name: 'Privacy' });

    await queryClient
      .fetchQuery({ queryKey: queryKeys.lists.all, queryFn: () => apiFetch('/task-lists') })
      .catch(() => undefined);

    await waitFor(() => expect(queryClient.getQueryData(queryKeys.lists.all)).toBeUndefined());
    expect(router.state.location.pathname).toBe('/privacy');
  });

  it('handleUnauthorized_NavigationStillPending_GuardUnmountsSignedInPageAtOnce', async () => {
    stubCaches();
    const queryClient = createTestQueryClient();
    queryClient.setQueryData(queryKeys.me, testUser);
    renderWithProviders(
      <Routes>
        <Route element={<RequireAuth />}>
          <Route path="/today" element={<h1>Today</h1>} />
        </Route>
        <Route path="/login" element={<h1>Sign in</h1>} />
      </Routes>,
      { route: '/today', queryClient },
    );
    expect(screen.getByRole('heading', { name: 'Today' })).toBeInTheDocument();
    // Like a router still loading the sign-in chunk: its navigation never finishes here.
    const router = {
      state: { location: { pathname: '/today', search: '', hash: '' } },
      navigate: vi.fn(() => new Promise<void>(() => undefined)),
    } as unknown as Parameters<typeof handleUnauthorized>[1];

    await act(async () => {
      await handleUnauthorized(queryClient, router);
    });

    // The guard saw "signed out": the page (and its queries) are gone, so nothing can refetch and 401 again.
    expect(await screen.findByRole('heading', { name: 'Sign in' })).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Today' })).not.toBeInTheDocument();
  });
});
