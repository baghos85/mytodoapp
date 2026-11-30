import { expect, type Locator, type Page } from '@playwright/test';

/** The smart views, in the main navigation on every breakpoint (`/lists` is only in the mobile one). */
export type ViewName = 'Today' | 'Upcoming' | 'Completed';

/**
 * Goes to a smart view through the main navigation (sidebar on desktop, bottom navigation on mobile,
 * SPEC 6.2) and waits for its page heading. In the sidebar the Today link's name includes its count
 * ("Today, 3 open tasks"), so the name is matched up to that comma.
 */
export async function openView(page: Page, view: ViewName): Promise<void> {
  await page
    .getByRole('navigation', { name: 'Main' })
    .getByRole('link', { name: new RegExp(`^${view}(,|$)`) })
    .click();
  await expect(page).toHaveURL(new RegExp(`/${view.toLowerCase()}$`));
  await expect(pageHeading(page, view)).toBeVisible();
}

/** The page's `<h1>` (the mobile top bar title is not a heading). */
export function pageHeading(page: Page, name: string): Locator {
  return page.getByRole('heading', { name, level: 1, exact: true });
}

/** Today's inline quick add (SPEC 6.3). */
export function quickAddField(page: Page): Locator {
  return page.getByRole('textbox', { name: 'Add a task for today' });
}

/** Adds a task due today with the quick add on `/today` and waits until its row is shown. */
export async function quickAdd(page: Page, title: string): Promise<void> {
  await quickAddField(page).fill(title);
  await quickAddField(page).press('Enter');
  await expect(taskCheckbox(page, title)).toBeVisible();
  await expect(quickAddField(page)).toHaveValue('');
}

/** A task row's completion checkbox; its accessible name is the task title. */
export function taskCheckbox(page: Page, title: string): Locator {
  return page.getByRole('main').getByRole('checkbox', { name: title, exact: true });
}

/** The row (`<li>`) of a task inside `scope`. */
export function taskRow(scope: Locator, title: string): Locator {
  // A `has` locator is resolved inside each list item, so it must not start from `main`.
  return scope
    .getByRole('listitem')
    .filter({ has: scope.page().getByRole('checkbox', { name: title, exact: true }) });
}

/** A task row's title button, which opens the task dialog. */
export function taskTitleButton(page: Page, title: string): Locator {
  return page.getByRole('main').getByRole('button', { name: title, exact: true });
}

/** The "Sign out" button on the Account page (the sidebar / account menu have their own). */
export async function signOutFromAccountPage(page: Page): Promise<void> {
  await page.goto('/account');
  await expect(pageHeading(page, 'Account')).toBeVisible();
  await page.getByRole('main').getByRole('button', { name: 'Sign out' }).click();
  await expect(page).toHaveURL(/\/login$/);
  await expect(pageHeading(page, 'Sign in')).toBeVisible();
}

/**
 * Goes to `/lists` the way a user does: the bottom navigation's "Lists" on mobile (SPEC 6.2). The
 * desktop sidebar has no link to `/lists` (its Lists section links each list), so desktop opens the URL.
 */
export async function openListsPage(page: Page, isMobile: boolean): Promise<void> {
  if (isMobile) {
    // A fresh test page is still `about:blank`: open the app first so the navigation exists.
    if (!page.url().startsWith('http')) {
      await page.goto('/today');
      await expect(pageHeading(page, 'Today')).toBeVisible();
    }
    await page.getByRole('navigation', { name: 'Main' }).getByRole('link', { name: 'Lists' }).click();
  } else {
    await page.goto('/lists');
  }
  await expect(page).toHaveURL(/\/lists$/);
  await expect(pageHeading(page, 'Lists')).toBeVisible();
}

/** The desktop sidebar's "Lists" section (also in the tablet drawer; not on mobile). */
export function sidebarLists(page: Page): Locator {
  return page.getByRole('navigation', { name: 'Lists' });
}

/**
 * A list's link with its open-task count, on `/lists` (`scope` = `main`) or in the sidebar. The
 * accessible name is "<name>, <n> open task(s)" (SPEC 6.2 Counts, always a number incl. `0`).
 */
export function listLink(scope: Locator, name: string, openTasks: number): Locator {
  const count = `${openTasks} open ${openTasks === 1 ? 'task' : 'tasks'}`;
  return scope.getByRole('link', { name: `${name}, ${count}`, exact: true });
}

/** Any link to the list `name`, whatever its count (to assert that a list is gone). */
export function anyListLink(scope: Locator, name: string): Locator {
  const escaped = name.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
  return scope.getByRole('link', { name: new RegExp(`^${escaped}, \\d+ open tasks?$`) });
}

/** The list page's inline quick add (SPEC 6.3: no due date, Medium priority). */
export function listQuickAddField(page: Page, listName: string): Locator {
  return page.getByRole('textbox', { name: `Add a task to ${listName}`, exact: true });
}

/** Adds a task with the list page's quick add and waits until its row is shown. */
export async function quickAddToList(page: Page, listName: string, title: string): Promise<void> {
  const field = listQuickAddField(page, listName);
  await field.fill(title);
  await field.press('Enter');
  await expect(taskCheckbox(page, title)).toBeVisible();
  await expect(field).toHaveValue('');
}

/**
 * Today's date (`YYYY-MM-DD`) in the browser's time zone (pinned in `playwright.config.ts`): the same
 * date the app sends as "today" (SPEC 5.1), for the one journey that types a due date into the dialog.
 */
export function browserToday(page: Page): Promise<string> {
  return page.evaluate(() => new Intl.DateTimeFormat('en-CA').format(new Date()));
}
