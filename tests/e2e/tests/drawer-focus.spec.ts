import { expect, test } from '@playwright/test';
import { pageHeading } from '../support/app';
import { registerAndSignIn } from '../support/users';

// Issue #54: when a dialog closes *because of* a navigation, its queued `close` event must not take focus
// back from the new page's heading (SPEC 7.3). jsdom closes dialogs synchronously, so only a real browser
// shows it.

test.describe('tablet drawer focus', () => {
  // The drawer exists at tablet width; the mobile project has the bottom navigation instead.
  test.skip(({ isMobile }) => isMobile, 'No drawer on mobile');

  test.beforeEach(async ({ page }) => {
    await registerAndSignIn(page);
  });

  test('"+ New list" from the drawer: after Save the new list heading has focus', async ({ page }) => {
    await page.setViewportSize({ width: 800, height: 700 });
    await page.goto('/today');
    await expect(pageHeading(page, 'Today')).toBeVisible();
    const menuButton = page.getByRole('button', { name: 'Open navigation' });
    await menuButton.click();
    const drawer = page.getByRole('dialog', { name: 'Menu' });
    await drawer.getByRole('button', { name: 'New list' }).click();
    const dialog = page.getByRole('dialog', { name: 'New list' });
    await dialog.getByRole('textbox', { name: 'Name' }).fill('Groceries');

    await dialog.getByRole('button', { name: 'Save' }).click();

    await expect(page).toHaveURL(/\/lists\/[^/]+$/);
    await expect(drawer).toBeHidden();
    const heading = pageHeading(page, 'Groceries');
    await expect(heading).toBeFocused();
    await expect(menuButton).not.toBeFocused();
  });
});
