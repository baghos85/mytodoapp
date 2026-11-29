import { expect, test } from '@playwright/test';
import { pageHeading, quickAdd, quickAddField, taskCheckbox } from '../support/app';
import { registerAndSignIn } from '../support/users';

const OFFLINE_BANNER = "You're offline. Showing saved data; changes are disabled.";

// Journey 5 (issue #41): offline banner and disabled mutating controls (SPEC 6.5), enabled again online.
test('going offline shows the banner and disables changes; back online enables them', async ({
  page,
  context,
}) => {
  await registerAndSignIn(page);
  await page.goto('/today');
  await expect(pageHeading(page, 'Today')).toBeVisible();
  await quickAdd(page, 'Water the plants');

  const addButton = page.getByRole('form', { name: 'Quick add' }).getByRole('button', { name: 'Add' });
  const checkbox = taskCheckbox(page, 'Water the plants');

  await test.step('offline: banner shown, quick add and checkboxes disabled', async () => {
    await context.setOffline(true);
    await expect(page.getByText(OFFLINE_BANNER, { exact: true })).toBeVisible();
    await expect(quickAddField(page)).toBeDisabled();
    await expect(addButton).toBeDisabled();
    await expect(checkbox).toBeDisabled();
    // The saved data stays on screen.
    await expect(checkbox).not.toBeChecked();
  });

  await test.step('back online: banner gone, controls enabled', async () => {
    await context.setOffline(false);
    await expect(page.getByText(OFFLINE_BANNER, { exact: true })).toBeHidden();
    await expect(quickAddField(page)).toBeEnabled();
    await expect(addButton).toBeEnabled();
    await expect(checkbox).toBeEnabled();
  });
});
