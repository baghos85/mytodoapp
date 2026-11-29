import { expect, test } from '@playwright/test';
import { openView, pageHeading, quickAdd, taskCheckbox } from '../support/app';
import { uniqueUser } from '../support/users';

// Journey 1 (issue #41): register → Today → quick add → complete → Completed → uncomplete → Today.
test('register, add a task for today, complete it and uncomplete it from Completed', async ({ page }) => {
  const user = uniqueUser();

  await test.step('register through the UI and land on Today, signed in', async () => {
    await page.goto('/register');
    await expect(pageHeading(page, 'Create account')).toBeVisible();
    await page.getByLabel('Email').fill(user.email);
    await page.getByLabel('Password', { exact: true }).fill(user.password);
    await page.getByLabel('Confirm password').fill(user.password);
    await page.getByRole('button', { name: 'Create account' }).click();

    await expect(page).toHaveURL(/\/today$/);
    await expect(pageHeading(page, 'Today')).toBeVisible();
    await expect(page.getByText('Nothing due today. Enjoy your day!')).toBeVisible();
  });

  await test.step('quick add "Buy milk": it shows in the Today section', async () => {
    await quickAdd(page, 'Buy milk');
    const todaySection = page.getByRole('region', { name: 'Today', exact: true });
    await expect(todaySection.getByRole('checkbox', { name: 'Buy milk', exact: true })).not.toBeChecked();
    await expect(page.getByText('Nothing due today. Enjoy your day!')).toBeHidden();
  });

  await test.step('complete it: the row leaves Today and an Undo toast is shown', async () => {
    await taskCheckbox(page, 'Buy milk').click();
    await expect(page.getByText('Task completed.', { exact: true })).toBeVisible();
    await expect(page.getByRole('button', { name: 'Undo' })).toBeVisible();
    await expect(taskCheckbox(page, 'Buy milk')).toHaveCount(0);
  });

  await test.step('it is listed, checked, in Completed', async () => {
    await openView(page, 'Completed');
    await expect(taskCheckbox(page, 'Buy milk')).toBeChecked();
  });

  await test.step('uncheck it in Completed: it is back in Today', async () => {
    await taskCheckbox(page, 'Buy milk').click();
    await expect(page.getByText('Task marked as not done.', { exact: true })).toBeVisible();
    await expect(page.getByText('No completed tasks yet.')).toBeVisible();

    await openView(page, 'Today');
    await expect(taskCheckbox(page, 'Buy milk')).not.toBeChecked();
  });
});
