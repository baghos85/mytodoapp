import { expect, test } from '@playwright/test';
import { completeTask, createInboxTask } from '../support/api';
import { pageHeading, quickAdd, taskCheckbox } from '../support/app';
import { expectNoSeriousA11yViolations } from '../support/axe';
import { registerAndSignIn } from '../support/users';

// Journey 7 (issue #41): no serious/critical axe violations (SPEC 7.3), on both projects.

test.describe('signed out', () => {
  for (const { path, heading } of [
    { path: '/login', heading: 'Sign in' },
    { path: '/register', heading: 'Create account' },
    { path: '/privacy', heading: 'Privacy' },
  ]) {
    test(`${path} has no serious accessibility violations`, async ({ page }) => {
      await page.goto(path);
      await expect(pageHeading(page, heading)).toBeVisible();
      await expectNoSeriousA11yViolations(page);
    });
  }
});

test.describe('signed in', () => {
  test.beforeEach(async ({ page }) => {
    await registerAndSignIn(page);
  });

  test('/today with a task has no serious accessibility violations', async ({ page }) => {
    await page.goto('/today');
    await expect(pageHeading(page, 'Today')).toBeVisible();
    await quickAdd(page, 'Accessible task');
    await expectNoSeriousA11yViolations(page);
  });

  test('/upcoming and its task dialog have no serious accessibility violations', async ({ page }) => {
    await page.goto('/upcoming');
    await expect(pageHeading(page, 'Upcoming')).toBeVisible();
    await expect(page.getByText('No upcoming tasks.')).toBeVisible();
    await expectNoSeriousA11yViolations(page);

    await page.getByRole('button', { name: 'Add task' }).click();
    const dialog = page.getByRole('dialog', { name: 'New task' });
    await expect(dialog.getByRole('combobox', { name: 'List' })).toBeEnabled();
    await expectNoSeriousA11yViolations(page);
  });

  test('/completed with a task has no serious accessibility violations', async ({ page }) => {
    const task = await createInboxTask(page.request, 'Finished task');
    await completeTask(page.request, task.id);
    await page.goto('/completed');
    await expect(pageHeading(page, 'Completed')).toBeVisible();
    await expect(taskCheckbox(page, 'Finished task')).toBeChecked();
    await expectNoSeriousA11yViolations(page);
  });

  test('/account has no serious accessibility violations', async ({ page }) => {
    await page.goto('/account');
    await expect(pageHeading(page, 'Account')).toBeVisible();
    await expect(page.getByRole('heading', { name: 'Danger zone' })).toBeVisible();
    await expectNoSeriousA11yViolations(page);
  });

  test('/assistant with an answer has no serious accessibility violations', async ({ page }) => {
    // Compose sets `Assistant__UseFakeModel`, so every user may use the scripted assistant (SPEC 11.16).
    await page.goto('/assistant');
    await expect(pageHeading(page, 'Assistant')).toBeVisible();
    const field = page.getByRole('textbox', { name: 'Message' });
    await expectNoSeriousA11yViolations(page);

    await field.fill('Hello');
    await field.press('Enter');
    const conversation = page.getByRole('region', { name: 'Conversation' });
    await expect(conversation.getByText('Hello from the scripted assistant.')).toBeVisible();
    await expect(page.getByRole('main').getByRole('button', { name: 'Send' })).toBeVisible();
    await expectNoSeriousA11yViolations(page);
  });

  test('/privacy while signed in has no serious accessibility violations', async ({ page }) => {
    await page.goto('/privacy');
    await expect(pageHeading(page, 'Privacy')).toBeVisible();
    await expectNoSeriousA11yViolations(page);
  });
});
