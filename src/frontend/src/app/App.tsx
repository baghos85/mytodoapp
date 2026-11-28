import { useState } from 'react';
import { createBrowserRouter, RouterProvider } from 'react-router';
import { UpdatePrompt } from '../shared/pwa/UpdatePrompt';
import { AppProviders } from './providers';
import { createQueryClient } from './queryClient';
import { appRoutes } from './router';
import { handleUnauthorized } from './session';

function createAppClients() {
  const router = createBrowserRouter(appRoutes);
  const queryClient = createQueryClient({
    onUnauthorized: () => void handleUnauthorized(queryClient, router),
  });
  return { router, queryClient };
}

export function App() {
  const [{ router, queryClient }] = useState(createAppClients);

  return (
    <AppProviders queryClient={queryClient}>
      <RouterProvider router={router} />
      <UpdatePrompt />
    </AppProviders>
  );
}
