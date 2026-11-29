import { expect, request, type FullConfig } from '@playwright/test';

/**
 * `docker compose up --wait web` returns once the containers run, but the API (no compose healthcheck)
 * may still be starting, and nginx answers `502` until it is. Wait until a request through nginx reaches
 * the API (`GET /auth/me` → `401` when signed out), so the first test doesn't race the start-up.
 */
export default async function globalSetup(config: FullConfig): Promise<void> {
  const baseURL = config.projects[0]?.use.baseURL;
  if (!baseURL) throw new Error('playwright.config.ts must set use.baseURL.');

  const api = await request.newContext({ baseURL });
  try {
    await expect
      .poll(
        async () => {
          try {
            const response = await api.get('/api/v1/auth/me', { timeout: 5_000 });
            return response.status();
          } catch {
            return 0; // connection refused / reset while compose starts
          }
        },
        {
          message: `The app at ${baseURL} did not become ready. Did you run "docker compose up --build -d --wait web"?`,
          timeout: 120_000,
          intervals: [500, 1_000, 2_000],
        },
      )
      .toBe(401);
  } finally {
    await api.dispose();
  }
}
