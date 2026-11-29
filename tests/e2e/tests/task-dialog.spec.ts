import { expect, test } from '@playwright/test';
import { pageHeading, taskCheckbox, taskTitleButton } from '../support/app';
import { registerAndSignIn } from '../support/users';

// Journey 2 (issue #41): create from Upcoming (Inbox, due tomorrow), edit title and priority, delete.
test('create a task from Upcoming, edit its title and priority, then delete it', async ({ page }) => {
  await registerAndSignIn(page);
  await page.goto('/upcoming');
  await expect(pageHeading(page, 'Upcoming')).toBeVisible();
  await expect(page.getByText('No upcoming tasks.')).toBeVisible();

  const tomorrow = page.getByRole('region', { name: 'Tomorrow', exact: true });

  await test.step('"Add task" creates a task due tomorrow in the Inbox', async () => {
    await page.getByRole('button', { name: 'Add task' }).click();
    const dialog = page.getByRole('dialog', { name: 'New task' });
    await expect(dialog).toBeVisible();
    // Defaults (SPEC 6.3): due tomorrow (filled in), Medium priority, the Inbox.
    await expect(dialog.getByLabel('Due date')).not.toHaveValue('');
    await expect(dialog.getByRole('combobox', { name: 'Priority' })).toHaveValue('medium');
    await expect(dialog.getByRole('combobox', { name: 'List' })).toContainText('Inbox');

    await dialog.getByRole('textbox', { name: 'Title' }).fill('Call the dentist');
    await dialog.getByRole('button', { name: 'Save' }).click();
    await expect(dialog).toBeHidden();

    await expect(tomorrow.getByRole('checkbox', { name: 'Call the dentist', exact: true })).toBeVisible();
    const row = tomorrow.getByRole('listitem').filter({ has: taskCheckbox(page, 'Call the dentist') });
    await expect(row).toContainText('List: Inbox');
    await expect(row).toContainText('Priority: Medium');
  });

  await test.step('edit the title and the priority', async () => {
    await taskTitleButton(page, 'Call the dentist').click();
    const dialog = page.getByRole('dialog', { name: 'Edit task' });
    await expect(dialog.getByRole('textbox', { name: 'Title' })).toHaveValue('Call the dentist');

    await dialog.getByRole('textbox', { name: 'Title' }).fill('Call the dentist at 9');
    await dialog.getByRole('combobox', { name: 'Priority' }).selectOption({ label: 'High' });
    await dialog.getByRole('button', { name: 'Save' }).click();
    await expect(dialog).toBeHidden();

    const row = tomorrow
      .getByRole('listitem')
      .filter({ has: taskCheckbox(page, 'Call the dentist at 9') });
    await expect(row).toContainText('Priority: High');
    await expect(taskCheckbox(page, 'Call the dentist')).toHaveCount(0);
  });

  await test.step('delete it after "Delete this task?"', async () => {
    await taskTitleButton(page, 'Call the dentist at 9').click();
    const dialog = page.getByRole('dialog', { name: 'Edit task' });
    await dialog.getByRole('button', { name: 'Delete' }).click();

    const confirm = page.getByRole('dialog', { name: 'Delete this task?' });
    await expect(confirm).toContainText('Call the dentist at 9');
    await confirm.getByRole('button', { name: 'Delete' }).click();

    await expect(confirm).toBeHidden();
    await expect(dialog).toBeHidden();
    await expect(page.getByText('Task deleted.', { exact: true })).toBeVisible();
    await expect(page.getByText('No upcoming tasks.')).toBeVisible();
  });
});
