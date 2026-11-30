import { expect, test, type Page } from '@playwright/test';
import { createList } from '../support/api';
import {
  anyListLink,
  browserToday,
  listLink,
  listQuickAddField,
  openListsPage,
  openView,
  pageHeading,
  quickAdd,
  quickAddToList,
  sidebarLists,
  taskCheckbox,
  taskTitleButton,
} from '../support/app';
import { expectNoSeriousA11yViolations } from '../support/axe';
import { registerAndSignIn } from '../support/users';

// Lists journeys (issue #42): SPEC 2.2, 5.5, 6.2, 6.3. Each test registers its own user; both projects
// unless a test says otherwise. On desktop the sidebar's Lists section is checked too.

const NOT_FOUND = "This list doesn't exist.";
const DUPLICATE = 'A list with this name already exists.';

function main(page: Page) {
  return page.getByRole('main');
}

/** Creates a list through "+ New list" on `/lists` and waits for its page. */
async function createListViaUi(page: Page, isMobile: boolean, name: string): Promise<void> {
  await openListsPage(page, isMobile);
  await main(page).getByRole('button', { name: 'New list' }).click();
  const dialog = page.getByRole('dialog', { name: 'New list' });
  await dialog.getByRole('textbox', { name: 'Name' }).fill(name);
  await dialog.getByRole('button', { name: 'Save' }).click();
  await expect(dialog).toBeHidden();
  await expect(page).toHaveURL(/\/lists\/[0-9a-f-]{36}$/);
  await expect(pageHeading(page, name)).toBeVisible();
}

/** Opens `/lists/:id` of a list set up through the API. */
async function openList(page: Page, listId: string, name: string): Promise<void> {
  await page.goto(`/lists/${listId}`);
  await expect(pageHeading(page, name)).toBeVisible();
}

/** Opens the list page's menu and chooses an item. */
async function chooseListAction(page: Page, action: 'Rename' | 'Delete'): Promise<void> {
  await main(page).getByRole('button', { name: 'List actions' }).click();
  await main(page).getByRole('button', { name: action, exact: true }).click();
}

/** The list page's "Completed (n)" section (n = the list's `completedTaskCount`, SPEC 6.3). */
function completedSection(page: Page) {
  return main(page).getByRole('region', { name: /^Completed \(\d+\)$/ });
}

/** The "Completed (n)" disclosure button with exactly this count. */
function completedToggle(page: Page, count: number) {
  return main(page).getByRole('button', { name: `Completed (${count})`, exact: true });
}

test.beforeEach(async ({ page }) => {
  await registerAndSignIn(page);
});

// Journey 1
test('create a list from /lists: it opens, and is listed with the count 0', async ({ page, isMobile }) => {
  await createListViaUi(page, isMobile, 'Groceries');
  await expect(page.getByText('No tasks in this list. Add one above.')).toBeVisible();

  if (!isMobile) {
    await expect(listLink(sidebarLists(page), 'Groceries', 0)).toBeVisible();
    await expect(listLink(sidebarLists(page), 'Groceries', 0)).toHaveAttribute('aria-current', 'page');
  }

  await openListsPage(page, isMobile);
  const lists = main(page).getByRole('list');
  await expect(lists.getByRole('link')).toHaveText([/Inbox\s*0/, /Groceries\s*0/]);
  await expect(listLink(main(page), 'Inbox', 0)).toBeVisible();
  await expect(listLink(main(page), 'Groceries', 0)).toBeVisible();
});

// Journey 2
test('quick add in a list: counts update; an undated task is only in the list', async ({ page, isMobile }) => {
  const { id } = await createList(page.request, 'Errands');
  await openList(page, id, 'Errands');

  await test.step('quick add two tasks (no due date)', async () => {
    await quickAddToList(page, 'Errands', 'Post the letter');
    await quickAddToList(page, 'Errands', 'Pick up parcel');
    await expect(page.getByText('No tasks in this list. Add one above.')).toBeHidden();
    if (!isMobile) await expect(listLink(sidebarLists(page), 'Errands', 2)).toBeVisible();
  });

  await test.step('give one of them a due date of today in the task dialog', async () => {
    await taskTitleButton(page, 'Pick up parcel').click();
    const dialog = page.getByRole('dialog', { name: 'Edit task' });
    await dialog.getByLabel('Due date').fill(await browserToday(page));
    await dialog.getByRole('button', { name: 'Save' }).click();
    await expect(dialog).toBeHidden();
  });

  await test.step('/lists shows the count 2', async () => {
    await openListsPage(page, isMobile);
    await expect(listLink(main(page), 'Errands', 2)).toBeVisible();
    await expect(listLink(main(page), 'Inbox', 0)).toBeVisible();
  });

  await test.step('Today has the dated task only; Upcoming has neither', async () => {
    await openView(page, 'Today');
    await expect(taskCheckbox(page, 'Pick up parcel')).toBeVisible();
    await expect(taskCheckbox(page, 'Post the letter')).toHaveCount(0);
    if (!isMobile) await expect(listLink(sidebarLists(page), 'Errands', 2)).toBeVisible();

    await openView(page, 'Upcoming');
    await expect(page.getByText('No upcoming tasks.')).toBeVisible();
    await expect(taskCheckbox(page, 'Post the letter')).toHaveCount(0);
  });

  await test.step('both are still in the list view', async () => {
    await openList(page, id, 'Errands');
    await expect(taskCheckbox(page, 'Post the letter')).not.toBeChecked();
    await expect(taskCheckbox(page, 'Pick up parcel')).not.toBeChecked();
  });
});

// Journey 3
test('complete a task in a list, find it under Completed, and uncomplete it', async ({ page }) => {
  const { id } = await createList(page.request, 'Chores');
  await openList(page, id, 'Chores');
  await quickAddToList(page, 'Chores', 'Water plants');
  await quickAddToList(page, 'Chores', 'Take out bins');
  await expect(completedToggle(page, 0)).toHaveAttribute('aria-expanded', 'false');

  await test.step('complete it: it leaves the open tasks, and "Completed (1)" before expanding', async () => {
    await taskCheckbox(page, 'Water plants').click();
    await expect(page.getByText('Task completed.', { exact: true })).toBeVisible();
    await expect(taskCheckbox(page, 'Water plants')).toHaveCount(0);
    await expect(taskCheckbox(page, 'Take out bins')).not.toBeChecked();
    await expect(completedToggle(page, 1)).toHaveAttribute('aria-expanded', 'false');
  });

  await test.step('expand "Completed (1)": it is there, checked', async () => {
    await completedToggle(page, 1).click();
    await expect(completedToggle(page, 1)).toHaveAttribute('aria-expanded', 'true');
    await expect(completedSection(page).getByRole('checkbox', { name: 'Water plants' })).toBeChecked();
  });

  await test.step('uncomplete it: it is back with the open tasks', async () => {
    await completedSection(page).getByRole('checkbox', { name: 'Water plants' }).click();
    await expect(page.getByText('Task marked as not done.', { exact: true })).toBeVisible();
    await expect(completedSection(page).getByText('No completed tasks in this list.')).toBeVisible();
    await expect(completedToggle(page, 0)).toBeVisible();
    await expect(taskCheckbox(page, 'Water plants')).toHaveCount(1);
    await expect(taskCheckbox(page, 'Water plants')).not.toBeChecked();
  });
});

// Journey 4
test('a duplicate list name in any casing is refused at the field', async ({ page, isMobile }) => {
  const { id } = await createList(page.request, 'Groceries');

  await test.step('create "gROCERIES"', async () => {
    await openListsPage(page, isMobile);
    await main(page).getByRole('button', { name: 'New list' }).click();
    const dialog = page.getByRole('dialog', { name: 'New list' });
    const name = dialog.getByRole('textbox', { name: 'Name' });
    await name.fill('  gROCERIES ');
    await dialog.getByRole('button', { name: 'Save' }).click();

    await expect(dialog.getByRole('alert')).toHaveText(DUPLICATE);
    await expect(name).toHaveAttribute('aria-invalid', 'true');
    await expect(name).toHaveAccessibleDescription(DUPLICATE);
    await expect(name).toBeFocused();
    await expect(page).toHaveURL(/\/lists$/);

    await dialog.getByRole('button', { name: 'Cancel' }).click();
    await expect(dialog).toBeHidden();
    await expect(anyListLink(main(page), 'gROCERIES')).toHaveCount(0);
  });

  await test.step('rename it to "INBOX"', async () => {
    await openList(page, id, 'Groceries');
    await chooseListAction(page, 'Rename');
    const dialog = page.getByRole('dialog', { name: 'Rename list' });
    const name = dialog.getByRole('textbox', { name: 'Name' });
    await name.fill('INBOX');
    await dialog.getByRole('button', { name: 'Save' }).click();

    await expect(name).toHaveAccessibleDescription(DUPLICATE);
    await expect(name).toHaveAttribute('aria-invalid', 'true');
    await dialog.getByRole('button', { name: 'Cancel' }).click();
    await expect(pageHeading(page, 'Groceries')).toBeVisible();
  });
});

// Journey 5
test('rename a list: heading, /lists and the sidebar show the new name', async ({ page, isMobile }) => {
  const { id } = await createList(page.request, 'Errands');
  await openList(page, id, 'Errands');
  await quickAddToList(page, 'Errands', 'Return books');

  await chooseListAction(page, 'Rename');
  const dialog = page.getByRole('dialog', { name: 'Rename list' });
  const name = dialog.getByRole('textbox', { name: 'Name' });
  await expect(name).toHaveValue('Errands');
  await name.fill('Shopping');
  await dialog.getByRole('button', { name: 'Save' }).click();
  await expect(dialog).toBeHidden();

  await expect(pageHeading(page, 'Shopping')).toBeVisible();
  await expect(listQuickAddField(page, 'Shopping')).toBeVisible();
  await expect(page).toHaveTitle(/^Shopping/);
  if (!isMobile) {
    await expect(listLink(sidebarLists(page), 'Shopping', 1)).toBeVisible();
    await expect(anyListLink(sidebarLists(page), 'Errands')).toHaveCount(0);
  }

  await openListsPage(page, isMobile);
  await expect(listLink(main(page), 'Shopping', 1)).toBeVisible();
  await expect(anyListLink(main(page), 'Errands')).toHaveCount(0);
});

// Journey 6
test('delete a list after confirming: it and its tasks are gone everywhere', async ({ page, isMobile }) => {
  const { id } = await createList(page.request, 'Trip');

  await test.step('set up: a task due today and a completed task in the list', async () => {
    await page.goto('/today');
    await expect(pageHeading(page, 'Today')).toBeVisible();
    await quickAdd(page, 'Book hotel');
    await taskTitleButton(page, 'Book hotel').click();
    const dialog = page.getByRole('dialog', { name: 'Edit task' });
    await dialog.getByRole('combobox', { name: 'List' }).selectOption({ label: 'Trip' });
    await dialog.getByRole('button', { name: 'Save' }).click();
    await expect(dialog).toBeHidden();

    await openList(page, id, 'Trip');
    await expect(taskCheckbox(page, 'Book hotel')).toBeVisible();
    await quickAddToList(page, 'Trip', 'Renew passport');
    await taskCheckbox(page, 'Renew passport').click();
    await expect(taskCheckbox(page, 'Renew passport')).toHaveCount(0);
    await expect(completedToggle(page, 1)).toBeVisible();
  });

  await test.step('Cancel keeps the list', async () => {
    await chooseListAction(page, 'Delete');
    const dialog = page.getByRole('dialog', { name: 'Delete list' });
    // One open + one completed task (SPEC 6.3: openTaskCount + completedTaskCount).
    await expect(dialog.getByText("Delete list 'Trip' and its 2 tasks? This can't be undone.")).toBeVisible();
    await dialog.getByRole('button', { name: 'Cancel' }).click();
    await expect(dialog).toBeHidden();
    await expect(pageHeading(page, 'Trip')).toBeVisible();
  });

  await test.step('Delete goes to /lists without the list', async () => {
    await chooseListAction(page, 'Delete');
    const dialog = page.getByRole('dialog', { name: 'Delete list' });
    await dialog.getByRole('button', { name: 'Delete', exact: true }).click();

    await expect(page).toHaveURL(/\/lists$/);
    await expect(pageHeading(page, 'Lists')).toBeVisible();
    await expect(page.getByText('List deleted.', { exact: true })).toBeVisible();
    await expect(listLink(main(page), 'Inbox', 0)).toBeVisible();
    await expect(anyListLink(main(page), 'Trip')).toHaveCount(0);
    if (!isMobile) await expect(anyListLink(sidebarLists(page), 'Trip')).toHaveCount(0);
  });

  await test.step('its tasks are gone from Today and Completed, and its page is a 404', async () => {
    await openView(page, 'Today');
    await expect(page.getByText('Nothing due today. Enjoy your day!')).toBeVisible();
    await expect(taskCheckbox(page, 'Book hotel')).toHaveCount(0);

    await openView(page, 'Completed');
    await expect(page.getByText('No completed tasks yet.')).toBeVisible();
    await expect(taskCheckbox(page, 'Renew passport')).toHaveCount(0);

    await page.goto(`/lists/${id}`);
    await expect(pageHeading(page, NOT_FOUND)).toBeVisible();
  });
});

// Journey 7
test('the Inbox has no Rename or Delete', async ({ page, isMobile }) => {
  await openListsPage(page, isMobile);
  await listLink(main(page), 'Inbox', 0).click();
  await expect(pageHeading(page, 'Inbox')).toBeVisible();
  await expect(listQuickAddField(page, 'Inbox')).toBeVisible();

  await expect(main(page).getByRole('button', { name: 'List actions' })).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'Rename', exact: true })).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'Delete', exact: true })).toHaveCount(0);
});

// Journey 8
test("an unknown or another user's list shows \"This list doesn't exist.\"", async ({
  page,
  browser,
}, testInfo) => {
  await test.step('a random id', async () => {
    await page.goto(`/lists/${crypto.randomUUID()}`);
    await expect(pageHeading(page, NOT_FOUND)).toBeVisible();
    await expect(main(page).getByRole('button', { name: 'List actions' })).toHaveCount(0);
    await main(page).getByRole('link', { name: 'Go to Today' }).click();
    await expect(page).toHaveURL(/\/today$/);
    await expect(pageHeading(page, 'Today')).toBeVisible();
  });

  await test.step("user B opens user A's list", async () => {
    const { id } = await createList(page.request, 'Private plans');
    await openList(page, id, 'Private plans');
    await quickAddToList(page, 'Private plans', 'Secret task of user A');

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
      await pageB.goto(`/lists/${id}`);
      await expect(pageHeading(pageB, NOT_FOUND)).toBeVisible();
      await expect(pageB.getByText('Private plans')).toHaveCount(0);
      await expect(pageB.getByText('Secret task of user A')).toHaveCount(0);
      await expect(pageB.getByRole('main').getByRole('link', { name: 'Go to Today' })).toHaveAttribute(
        'href',
        '/today',
      );
    } finally {
      await contextB.close();
    }
  });
});

// Journey 9
test('desktop: the sidebar Today count matches the Today view', async ({ page, isMobile }) => {
  test.skip(isMobile, 'No sidebar on mobile');
  const { id } = await createList(page.request, 'Someday');
  await openList(page, id, 'Someday');
  await quickAddToList(page, 'Someday', 'Undated idea');

  await openView(page, 'Today');
  await expect(page.getByText('Nothing due today. Enjoy your day!')).toBeVisible();
  const mainNav = page.getByRole('navigation', { name: 'Main' });
  await expect(mainNav.getByRole('link', { name: 'Today, 0 open tasks', exact: true })).toBeVisible();

  await quickAdd(page, 'Call the bank');
  await expect(mainNav.getByRole('link', { name: 'Today, 1 open task', exact: true })).toBeVisible();
  await quickAdd(page, 'Pay rent');
  await expect(mainNav.getByRole('link', { name: 'Today, 2 open tasks', exact: true })).toBeVisible();
  await expect(main(page).getByRole('checkbox')).toHaveCount(2);

  await taskCheckbox(page, 'Call the bank').click();
  await expect(taskCheckbox(page, 'Call the bank')).toHaveCount(0);
  await expect(mainNav.getByRole('link', { name: 'Today, 1 open task', exact: true })).toBeVisible();
  await expect(main(page).getByRole('checkbox')).toHaveCount(1);
});

// Journey 10
test('/lists, /lists/:listId and the list dialogs have no serious accessibility violations', async ({
  page,
  isMobile,
}) => {
  const { id } = await createList(page.request, 'Errands');

  await test.step('/lists and the New list dialog', async () => {
    await openListsPage(page, isMobile);
    await expect(listLink(main(page), 'Errands', 0)).toBeVisible();
    await expectNoSeriousA11yViolations(page);

    await main(page).getByRole('button', { name: 'New list' }).click();
    const dialog = page.getByRole('dialog', { name: 'New list' });
    await dialog.getByRole('button', { name: 'Save' }).click();
    await expect(dialog.getByRole('alert')).toBeVisible();
    await expectNoSeriousA11yViolations(page);
    await page.keyboard.press('Escape');
    await expect(dialog).toBeHidden();
  });

  await test.step('/lists/:listId with open and completed tasks', async () => {
    await openList(page, id, 'Errands');
    await expect(page.getByText('No tasks in this list. Add one above.')).toBeVisible();
    await expectNoSeriousA11yViolations(page);

    await quickAddToList(page, 'Errands', 'Buy stamps');
    await quickAddToList(page, 'Errands', 'Post parcel');
    await taskCheckbox(page, 'Post parcel').click();
    await expect(taskCheckbox(page, 'Post parcel')).toHaveCount(0);
    await completedToggle(page, 1).click();
    await expect(completedSection(page).getByRole('checkbox', { name: 'Post parcel' })).toBeChecked();
    await expectNoSeriousA11yViolations(page);
  });

  await test.step('the open menu, the Rename and the Delete dialogs', async () => {
    await main(page).getByRole('button', { name: 'List actions' }).click();
    await expect(main(page).getByRole('button', { name: 'Rename', exact: true })).toBeVisible();
    await expectNoSeriousA11yViolations(page);

    await main(page).getByRole('button', { name: 'Rename', exact: true }).click();
    const rename = page.getByRole('dialog', { name: 'Rename list' });
    await expect(rename.getByRole('textbox', { name: 'Name' })).toHaveValue('Errands');
    await expectNoSeriousA11yViolations(page);
    await rename.getByRole('button', { name: 'Cancel' }).click();
    await expect(rename).toBeHidden();

    await chooseListAction(page, 'Delete');
    const remove = page.getByRole('dialog', { name: 'Delete list' });
    await expect(remove.getByRole('button', { name: 'Delete', exact: true })).toBeVisible();
    await expectNoSeriousA11yViolations(page);
    await remove.getByRole('button', { name: 'Cancel' }).click();
    await expect(remove).toBeHidden();
  });

  await test.step('the not-found page', async () => {
    await page.goto(`/lists/${crypto.randomUUID()}`);
    await expect(pageHeading(page, NOT_FOUND)).toBeVisible();
    await expectNoSeriousA11yViolations(page);
  });
});
