import type { QueryClient } from '@tanstack/react-query';
import { render } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { ReactElement } from 'react';
import { createMemoryRouter, RouterProvider, useParams } from 'react-router';
import { AppProviders } from '../app/providers';
import { createTestQueryClient } from './renderWithProviders';

function ListStandIn() {
  const { listId } = useParams();
  return <h1>{`List ${listId ?? ''}`}</h1>;
}

/**
 * Renders `ui` at `/start` with stand-in pages at `/lists` ("All lists") and `/lists/:listId`
 * ("List <id>"), so a component that navigates can be tested without the real pages.
 */
export function renderWithRouter(
  ui: ReactElement,
  queryClient: QueryClient = createTestQueryClient(),
) {
  const user = userEvent.setup();
  const router = createMemoryRouter(
    [
      { path: '/start', element: ui },
      { path: '/lists', element: <h1>All lists</h1> },
      { path: '/lists/:listId', element: <ListStandIn /> },
    ],
    { initialEntries: ['/start'] },
  );
  const result = render(
    <AppProviders queryClient={queryClient}>
      <RouterProvider router={router} />
    </AppProviders>,
  );
  return { user, router, queryClient, ...result };
}
