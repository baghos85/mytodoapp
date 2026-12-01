import { expect, test, type Locator, type Page } from '@playwright/test';
import { quickAdd, taskTitleButton } from '../support/app';
import { registerAndSignIn } from '../support/users';

// A controlling service worker would hide the requests from `page.route`.
test.use({ serviceWorkers: 'block' });

/** Answers the next task write with `500`, after `button` has been painted in its loading state. */
async function failWhileLoading(page: Page, button: Locator): Promise<void> {
  await page.route(
    /\/api\/v1\/tasks\/[^/?]+$/,
    async (route) => {
      await expect(button).toHaveAttribute('aria-busy', 'true');
      // A button that can't keep focus loses it when the page is rendered.
      await page.evaluate(
        () => new Promise((resolve) => requestAnimationFrame(() => requestAnimationFrame(resolve))),
      );
      await route.fulfill({ status: 500, contentType: 'application/problem+json', body: '{}' });
    },
    { times: 1 },
  );
}

// Issue #87 (SPEC 7.3): the pressed button keeps focus, so keyboard users keep their place.
test('a failed Save or Delete keeps focus on the pressed button', async ({ page }) => {
  await registerAndSignIn(page);
  await page.goto('/today');
  await quickAdd(page, 'Water the plants');
  await taskTitleButton(page, 'Water the plants').click();
  const dialog = page.getByRole('dialog', { name: 'Edit task' });

  await test.step('Save', async () => {
    const save = dialog.getByRole('button', { name: 'Save' });
    await failWhileLoading(page, save);
    await save.click();
    await expect(dialog.getByRole('alert')).toBeVisible();
    await expect(save).toBeFocused();
  });

  await test.step('Delete in the confirmation', async () => {
    await dialog.getByRole('button', { name: 'Delete' }).click();
    const confirm = page.getByRole('dialog', { name: 'Delete this task?' });
    const deleteButton = confirm.getByRole('button', { name: 'Delete' });
    await failWhileLoading(page, deleteButton);
    await deleteButton.press('Enter');
    await expect(confirm.getByRole('alert')).toBeVisible();
    await expect(deleteButton).toBeFocused();
  });
});
