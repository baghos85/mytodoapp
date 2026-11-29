import { defineConfig, devices } from '@playwright/test';

/**
 * E2E suite (SPEC 10.12) against the production-like topology from `docker compose up --build -d --wait web`
 * (nginx + API + SQL Server) at http://localhost:8080. There is no `webServer`: CI and the developer start
 * compose themselves (tests/e2e/README.md).
 */
const isCi = Boolean(process.env.CI);
const baseURL = process.env.E2E_BASE_URL ?? 'http://localhost:8080';

/**
 * Pinned per project so "today" / "tomorrow" are the same for the browser and for the API (which gets
 * the browser's time zone as `timeZone`, SPEC 5.1), whatever the machine's own time zone is.
 */
const timezoneId = 'Europe/Paris';
const locale = 'en-GB';

export default defineConfig({
  testDir: './tests',
  globalSetup: './global-setup.ts',
  fullyParallel: true,
  forbidOnly: isCi,
  retries: isCi ? 1 : 0,
  // Each test registers its own user, so tests can run in parallel against one stack.
  workers: isCi ? 2 : undefined,
  timeout: 60_000,
  expect: { timeout: 10_000 },
  reporter: isCi
    ? [['list'], ['html', { outputFolder: 'playwright-report', open: 'never' }]]
    : [['list'], ['html', { outputFolder: 'playwright-report', open: 'on-failure' }]],
  use: {
    baseURL,
    timezoneId,
    locale,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    video: 'off',
  },
  projects: [
    {
      name: 'chromium-desktop',
      use: { ...devices['Desktop Chrome'], viewport: { width: 1280, height: 800 }, timezoneId, locale },
    },
    {
      name: 'chromium-mobile',
      use: { ...devices['Pixel 7'], timezoneId, locale },
    },
  ],
});
