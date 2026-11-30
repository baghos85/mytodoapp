import { expect, test } from '@playwright/test';
import { createList, createTaskInList } from '../support/api';
import { openView, pageHeading, quickAdd, taskCheckbox } from '../support/app';
import {
  cachedApiBodies,
  cachedApiPaths,
  expectApiPathsCached,
  trackPendingApiRequests,
  waitForServiceWorkerControl,
} from '../support/pwa';
import { registerAndSignIn } from '../support/users';

// Issue #60: the PWA against the production build (SPEC 2.5 P1–P3, 6.5, 7.2, 7.5, 10.8). The service
// worker exists only in the built app served by the compose `web` container, which is what the suite uses
// (not the Vite dev server). Playwright allows service workers in browser contexts by default.

const OFFLINE_BANNER = "You're offline. Showing saved data; changes are disabled.";
const NOT_AVAILABLE_OFFLINE = "This page isn't available offline.";
const OFFLINE_SIGN_IN = 'You need a connection to sign in.';
const TODAY_EMPTY = 'Nothing due today. Enjoy your day!';

// Journey 1: P2 + P3. Today and a list page are loaded while the worker controls the page, then the app
// is reloaded offline: the app shell comes from the precache and the data from `api-v1`.
test('offline reload: the app shell and the last loaded tasks and list come from the service worker', async ({
  page,
  context,
}) => {
  await registerAndSignIn(page);
  const { id: listId } = await createList(page.request, 'Groceries');
  await createTaskInList(page.request, listId, 'Buy apples');

  await test.step('online: the service worker controls the app; load a list page and Today', async () => {
    await page.goto('/today');
    await expect(pageHeading(page, 'Today')).toBeVisible();
    await waitForServiceWorkerControl(page);

    await page.goto(`/lists/${listId}`);
    await expect(pageHeading(page, 'Groceries')).toBeVisible();
    await expect(taskCheckbox(page, 'Buy apples')).toBeVisible();

    await page.goto('/today');
    await expect(pageHeading(page, 'Today')).toBeVisible();
    await quickAdd(page, 'Water the plants');
    await expectApiPathsCached(page, [
      '/api/v1/auth/me',
      `/api/v1/task-lists/${listId}`,
      `/api/v1/task-lists/${listId}/tasks`,
    ]);
    // Today was cached (empty) on the first controlled load: wait for the refetch after the quick add.
    await expect
      .poll(async () => (await cachedApiBodies(page, '/api/v1/tasks/today')).join('\n'), {
        message: 'cached Today response includes the new task',
      })
      .toContain('Water the plants');
  });

  await test.step('offline reload of Today: banner and the saved task, its checkbox disabled', async () => {
    await context.setOffline(true);
    await page.reload();
    await expect(pageHeading(page, 'Today')).toBeVisible();
    await expect(page.getByText(OFFLINE_BANNER, { exact: true })).toBeVisible();
    await expect(taskCheckbox(page, 'Water the plants')).toBeVisible();
    await expect(taskCheckbox(page, 'Water the plants')).toBeDisabled();
  });

  await test.step('offline, opening the list page loads it from the cache', async () => {
    await page.goto(`/lists/${listId}`);
    await expect(pageHeading(page, 'Groceries')).toBeVisible();
    await expect(page.getByText(OFFLINE_BANNER, { exact: true })).toBeVisible();
    await expect(taskCheckbox(page, 'Buy apples')).toBeVisible();
    await expect(taskCheckbox(page, 'Buy apples')).toBeDisabled();
  });
});

// Journey 2: SPEC 6.5. A page whose data was never loaded has nothing in `api-v1`.
test('offline, a page not loaded before shows "This page isn\'t available offline."', async ({
  page,
  context,
}) => {
  await registerAndSignIn(page);
  await page.goto('/today');
  await expect(pageHeading(page, 'Today')).toBeVisible();
  await waitForServiceWorkerControl(page);
  await expect(page.getByText(TODAY_EMPTY, { exact: true })).toBeVisible();
  await expectApiPathsCached(page, ['/api/v1/auth/me', '/api/v1/tasks/today']);

  await context.setOffline(true);
  await page.reload();
  await expect(page.getByText(OFFLINE_BANNER, { exact: true })).toBeVisible();
  await expect(page.getByText(TODAY_EMPTY, { exact: true })).toBeVisible();

  await openView(page, 'Completed');
  await expect(page.getByText(NOT_AVAILABLE_OFFLINE, { exact: true })).toBeVisible();
});

// Journey 3: SPEC 7.2. Signing out deletes `api-v1`, so nothing of this user can be served offline.
test('signing out empties the api-v1 cache; offline, Today shows nothing of the previous user', async ({
  page,
  context,
  isMobile,
}) => {
  const user = await registerAndSignIn(page);
  await page.goto('/today');
  await expect(pageHeading(page, 'Today')).toBeVisible();
  await waitForServiceWorkerControl(page);
  await quickAdd(page, 'Private appointment');
  await expectApiPathsCached(page, ['/api/v1/auth/me', '/api/v1/tasks/today']);

  await test.step('sign out (online): api-v1 has no entries', async () => {
    // Sign out once the Account page's own requests are done: a response still on its way during sign out
    // is the race in #66 (covered by the test.fixme below), not what this journey checks.
    const pendingApiRequests = trackPendingApiRequests(page);
    await page.goto('/account');
    await expect(pageHeading(page, 'Account')).toBeVisible();
    // First the content those requests produce (so they have started), then none still running.
    await expect(page.getByRole('main')).toContainText(user.email); // GET /auth/me
    if (!isMobile) {
      // The desktop sidebar: the Today count (GET /tasks/today) and the lists (GET /task-lists).
      const sidebar = page.getByRole('complementary');
      await expect(sidebar.getByRole('link', { name: 'Today, 1 open task', exact: true })).toBeVisible();
      await expect(sidebar.getByRole('link', { name: /^Inbox, / })).toBeVisible();
    }
    await expect.poll(pendingApiRequests, { message: 'API requests still running' }).toBe(0);
    await page.getByRole('main').getByRole('button', { name: 'Sign out' }).click();
    await expect(page).toHaveURL(/\/login$/);
    await expect(pageHeading(page, 'Sign in')).toBeVisible();
    await expect.poll(() => cachedApiPaths(page), { message: 'api-v1 entries after sign out' }).toEqual([]);
  });

  await test.step('offline, /today shows no saved session or tasks', async () => {
    await context.setOffline(true);
    await page.goto('/today');
    // No cached `GET /auth/me`: the session can't be checked offline (the RequireAuth error state).
    await expect(page.getByRole('heading', { name: "Couldn't load your account", level: 1 })).toBeVisible();
    await expect(page.getByText('Private appointment')).toHaveCount(0);
    await expect(pageHeading(page, 'Today')).toHaveCount(0);
  });
});

// SPEC 7.2: a GET the server answered while still signed in, whose response reaches the service worker
// only after sign out cleared `api-v1`, must not be stored there. Cancelling the queries aborts the page's
// fetch but not the service worker's, and Workbox caches the late `200`.
// Bug #66 (https://github.com/baghos85/mytodoapp/issues/66): remove `fixme` once it is fixed.
test.describe('sign out while a response is on its way', () => {
  // The desktop sidebar loads lists and the Today count on /account; the mobile Account page loads neither.
  test.skip(({ isMobile }) => isMobile, 'No sidebar requests on the mobile Account page');

  test.fixme('a response still on its way when signing out is not stored in api-v1 afterwards', async ({
    page,
    context,
  }) => {
    await registerAndSignIn(page);
    await page.goto('/today');
    await expect(pageHeading(page, 'Today')).toBeVisible();
    await waitForServiceWorkerControl(page);

    // The server answers (while signed in), but the browser gets the response only after `release()`.
    let release: () => void = () => undefined;
    const released = new Promise<void>((resolve) => (release = resolve));
    let held = 0;
    let delivered = 0;
    await context.route(/\/api\/v1\/(task-lists|tasks\/today)(\?|$)/, async (route) => {
      const response = await route.fetch();
      held += 1;
      await released;
      await route.fulfill({ response });
      delivered += 1;
    });

    await page.goto('/account');
    await expect(pageHeading(page, 'Account')).toBeVisible();
    await expect.poll(() => held, { message: 'sidebar requests answered by the server' }).toBeGreaterThan(0);

    await page.getByRole('main').getByRole('button', { name: 'Sign out' }).click();
    await expect(pageHeading(page, 'Sign in')).toBeVisible();
    await expect.poll(() => cachedApiPaths(page), { message: 'api-v1 entries after sign out' }).toEqual([]);

    release();
    // The page's own fetches were aborted on sign out; the service worker's still get these responses.
    await expect.poll(() => delivered, { message: 'late responses delivered' }).toBe(held);
    // Workbox writes the cache right after delivering a response. One more round trip through the service
    // worker and the API (signed out: `401`, never cached) gives that write time to land before we look.
    expect(await page.evaluate(() => fetch('/api/v1/auth/me').then((response) => response.status))).toBe(401);
    expect(await cachedApiPaths(page), 'api-v1 entries after the late responses').toEqual([]);
  });
});

interface ManifestIcon {
  src: string;
  sizes: string;
  type?: string;
  purpose?: string;
}

function hasPurpose(icon: ManifestIcon, purpose: 'any' | 'maskable'): boolean {
  return (icon.purpose ?? 'any').split(/\s+/).includes(purpose);
}

// Journey 4: P1 / SPEC 7.5, 10.9. The manifest the browser installs the app from.
test('the web app manifest is served with its content type, start URL, display mode and icons', async ({
  request,
}) => {
  const response = await request.get('/manifest.webmanifest');
  expect(response.status()).toBe(200);
  expect(response.headers()['content-type']).toMatch(/^application\/manifest\+json\b/);

  const manifest = (await response.json()) as Record<string, unknown> & { icons?: ManifestIcon[] };
  expect(manifest).toMatchObject({
    name: 'MyTodoApp',
    short_name: 'Todo',
    start_url: '/today',
    scope: '/',
    display: 'standalone',
  });

  const icons = manifest.icons ?? [];
  expect(icons.some((icon) => icon.sizes === '192x192' && hasPurpose(icon, 'any'))).toBe(true);
  expect(icons.some((icon) => icon.sizes === '512x512' && hasPurpose(icon, 'any'))).toBe(true);
  expect(icons.some((icon) => icon.sizes === '512x512' && hasPurpose(icon, 'maskable'))).toBe(true);

  for (const icon of icons) {
    const iconResponse = await request.get(icon.src);
    expect(iconResponse.status(), icon.src).toBe(200);
    expect(iconResponse.headers()['content-type'], icon.src).toBe(icon.type ?? 'image/png');
  }

  // iOS doesn't read manifest icons: the 180×180 apple-touch-icon is linked from index.html (SPEC 7.5).
  const html = await (await request.get('/')).text();
  const appleTouchIcon = /<link rel="apple-touch-icon" href="([^"]+)" sizes="180x180"/.exec(html)?.[1];
  expect(appleTouchIcon, 'apple-touch-icon 180x180 in index.html').toBeDefined();
  const appleTouchIconResponse = await request.get(appleTouchIcon ?? '');
  expect(appleTouchIconResponse.status(), appleTouchIcon).toBe(200);
  expect(appleTouchIconResponse.headers()['content-type'], appleTouchIcon).toBe('image/png');
});

// Journey 5: SPEC 6.5. Signed out and offline, Sign in and Create account load from the precache and say
// that a connection is needed.
test('offline, sign in and register load from the service worker and say a connection is needed', async ({
  page,
  context,
}) => {
  await page.goto('/login');
  await expect(pageHeading(page, 'Sign in')).toBeVisible();
  await waitForServiceWorkerControl(page);

  await context.setOffline(true);
  await page.reload();
  await expect(pageHeading(page, 'Sign in')).toBeVisible();
  await expect(page.getByText(OFFLINE_SIGN_IN, { exact: true })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Sign in' })).toBeDisabled();

  await page.goto('/register');
  await expect(pageHeading(page, 'Create account')).toBeVisible();
  await expect(page.getByText(OFFLINE_SIGN_IN, { exact: true })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Create account' })).toBeDisabled();
});
