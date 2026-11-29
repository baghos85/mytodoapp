import { expect, test } from '@playwright/test';
import { pageHeading, signOutFromAccountPage } from '../support/app';
import { registerAndSignIn, signInViaUi } from '../support/users';

// Journey 3 (issue #41): sign out, protected route → /login?returnUrl, wrong password, sign in → returnUrl.
test('sign out, then sign in again and return to the page that was asked for', async ({ page }) => {
  const user = await registerAndSignIn(page);

  await test.step('sign out from the Account page → /login', async () => {
    await signOutFromAccountPage(page);
  });

  await test.step('a protected route redirects to /login with returnUrl', async () => {
    await page.goto('/upcoming');
    await expect(page).toHaveURL(/\/login\?returnUrl=%2Fupcoming$/);
    await expect(pageHeading(page, 'Sign in')).toBeVisible();
  });

  await test.step('a wrong password shows "Invalid email or password."', async () => {
    await signInViaUi(page, { email: user.email, password: `${user.password}-wrong` });
    await expect(page.getByRole('alert')).toHaveText('Invalid email or password.');
    await expect(page).toHaveURL(/\/login\?returnUrl=%2Fupcoming$/);
  });

  await test.step('the right password signs in and returns to returnUrl', async () => {
    await signInViaUi(page, user);
    await expect(page).toHaveURL(/\/upcoming$/);
    await expect(pageHeading(page, 'Upcoming')).toBeVisible();
  });
});

// Journey 4 (issue #41): delete the account with the password; signing in again fails.
test('delete the account from the Account page, then signing in fails', async ({ page }) => {
  const user = await registerAndSignIn(page);
  await page.goto('/account');
  await expect(pageHeading(page, 'Account')).toBeVisible();
  await expect(page.getByRole('main')).toContainText(user.email);

  await test.step('confirm with the password', async () => {
    await page.getByRole('main').getByRole('button', { name: 'Delete my account' }).click();
    const dialog = page.getByRole('dialog', { name: 'Delete your account?' });
    await expect(dialog).toContainText(
      "This permanently deletes your account, all your lists and all your tasks. This can't be undone.",
    );
    const confirm = dialog.getByRole('button', { name: 'Delete my account' });
    await expect(confirm).toBeDisabled();

    await dialog.getByLabel('Password').fill(user.password);
    await expect(confirm).toBeEnabled();
    await confirm.click();
  });

  await test.step('lands on /login with "Your account has been deleted."', async () => {
    await expect(page).toHaveURL(/\/login$/);
    await expect(pageHeading(page, 'Sign in')).toBeVisible();
    await expect(page.getByRole('status').filter({ hasText: 'Your account has been deleted.' })).toBeVisible();
  });

  await test.step('signing in with the deleted account fails', async () => {
    await signInViaUi(page, user);
    await expect(page.getByRole('alert')).toHaveText('Invalid email or password.');
    await expect(page).toHaveURL(/\/login$/);
  });
});
