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
