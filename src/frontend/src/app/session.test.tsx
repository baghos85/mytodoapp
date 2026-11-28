import { render, screen, waitFor } from '@testing-library/react';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { describe, expect, it } from 'vitest';
import { apiFetch } from '../shared/api/client';
import { queryKeys } from '../shared/api/queryKeys';
import { meHandler, problem, stubCaches, stubFetch, testUser } from '../test/fetchStub';
import { AppProviders } from './providers';
import { createQueryClient } from './queryClient';
import { appRoutes } from './router';
import { handleUnauthorized } from './session';

/** The app as `App.tsx` wires it (real query client with the global 401 handler), in memory. */
function renderApp(path: string) {
  const router = createMemoryRouter(appRoutes, { initialEntries: [path] });
  const queryClient = createQueryClient({
    onUnauthorized: () => void handleUnauthorized(queryClient, router),
  });
  render(
    <AppProviders queryClient={queryClient}>
      <RouterProvider router={router} />
    </AppProviders>,
  );
  return { router, queryClient };
}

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
});
