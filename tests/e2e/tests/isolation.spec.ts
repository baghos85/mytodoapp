import { expect, test } from '@playwright/test';
import { createInboxTask } from '../support/api';
import { pageHeading, quickAdd, taskCheckbox } from '../support/app';
import { registerAndSignIn } from '../support/users';

// Journey 6 (issue #41): user B never sees user A's tasks (SPEC A5), in a separate browser context.
test("another user never sees this user's tasks", async ({ page, browser }, testInfo) => {
  await registerAndSignIn(page);
  await page.goto('/today');
  await expect(pageHeading(page, 'Today')).toBeVisible();
  await quickAdd(page, 'Secret task of user A');
  const undated = await createInboxTask(page.request, 'Undated task of user A');

  // Same device / time zone / locale as the project, but its own cookies and storage.
  const { baseURL, timezoneId, locale, viewport, userAgent, deviceScaleFactor, isMobile, hasTouch } =
    testInfo.project.use;
  const contextB = await browser.newContext({
    baseURL,
    timezoneId,
    locale,
    viewport,
    userAgent,
    deviceScaleFactor,
    isMobile,
    hasTouch,
  });
  try {
    const pageB = await contextB.newPage();
    await registerAndSignIn(pageB);

    await pageB.goto('/today');
    await expect(pageHeading(pageB, 'Today')).toBeVisible();
    await expect(pageB.getByText('Nothing due today. Enjoy your day!')).toBeVisible();
    await expect(taskCheckbox(pageB, 'Secret task of user A')).toHaveCount(0);

    // Not even by id: another user's task is a 404 (SPEC 4.1, never leak existence).
    const response = await pageB.request.get(`/api/v1/tasks/${undated.id}`);
    expect(response.status()).toBe(404);

    // User A still sees their task.
    await page.reload();
    await expect(taskCheckbox(page, 'Secret task of user A')).toBeVisible();
  } finally {
    await contextB.close();
  }
});
