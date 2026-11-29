import { expect, test, type Locator, type Page } from '@playwright/test';
import { createLists } from '../support/api';
import { pageHeading } from '../support/app';
import { registerAndSignIn } from '../support/users';

// Issue #40: with 100 lists (the maximum, Inbox included) only the sidebar's Lists section scrolls; the
// Privacy link (and in the drawer the Close button) stay in view. Layout only exists in a real browser.

/** 99 + the Inbox = 100 lists. Zero-padded, so the API's name order is also the numeric order. */
const LIST_NAMES = Array.from({ length: 99 }, (_, index) => `List ${String(index + 1).padStart(3, '0')}`);
const LAST_LIST = LIST_NAMES[LIST_NAMES.length - 1];

function listsSection(scope: Page | Locator): Locator {
  return scope.getByRole('navigation', { name: 'Lists' });
}

/** The Lists section's scrolling `ul` (the one element that should overflow). */
function listsList(scope: Page | Locator): Locator {
  return listsSection(scope).getByRole('list');
}

/** How far an element can scroll vertically (0 = it doesn't scroll). */
function overflow(locator: Locator): Promise<number> {
  return locator.evaluate((element) => element.scrollHeight - element.clientHeight);
}

/** The same for the desktop `<aside>`, which has no accessible name: reached from the Main navigation. */
function asideOverflow(page: Page): Promise<number> {
  return page.getByRole('navigation', { name: 'Main' }).evaluate((nav) => {
    const aside = nav.closest('aside');
    if (!aside) throw new Error('The Main navigation is not in the desktop sidebar.');
    return aside.scrollHeight - aside.clientHeight;
  });
}

/** The same for the drawer body (`overflow-y: auto`): the dialog's child that holds the sidebar. */
function drawerBodyOverflow(drawer: Locator): Promise<number> {
  return drawer.getByRole('navigation', { name: 'Main' }).evaluate((nav) => {
    let body: Element = nav;
    while (body.parentElement && body.parentElement.tagName !== 'DIALOG') body = body.parentElement;
    if (!body.parentElement) throw new Error('The Main navigation is not in the drawer.');
    return body.scrollHeight - body.clientHeight;
  });
}

test.describe('sidebar with 100 lists', () => {
  // The sidebar exists from tablet width up; the mobile project has the bottom navigation instead.
  test.skip(({ isMobile }) => isMobile, 'No sidebar on mobile');

  test.beforeEach(async ({ page }) => {
    await registerAndSignIn(page);
    await createLists(page.request, LIST_NAMES);
  });

  test('desktop: only the Lists section scrolls; Privacy stays in view', async ({ page }) => {
    await page.setViewportSize({ width: 1280, height: 800 });
    await page.goto('/today');
    await expect(pageHeading(page, 'Today')).toBeVisible();
    const lists = listsSection(page);
    const lastLink = lists.getByRole('link', { name: `${LAST_LIST}, 0 open tasks` });
    await expect(lastLink).toBeAttached();
    const privacy = page.getByRole('link', { name: 'Privacy', exact: true });

    expect(await asideOverflow(page)).toBeLessThanOrEqual(0);
    expect(await overflow(listsList(page))).toBeGreaterThan(0);
    await expect(privacy).toBeInViewport({ ratio: 1 });

    await lastLink.scrollIntoViewIfNeeded();

    await expect(lastLink).toBeInViewport();
    await expect(privacy).toBeInViewport({ ratio: 1 });
    await expect(page.getByRole('link', { name: /^Today(,|$)/ })).toBeInViewport();
    expect(await asideOverflow(page)).toBeLessThanOrEqual(0);
  });

  test('tablet drawer: only the Lists section scrolls; Close and Privacy stay in view', async ({ page }) => {
    await page.setViewportSize({ width: 800, height: 700 });
    await page.goto('/today');
    await expect(pageHeading(page, 'Today')).toBeVisible();
    await page.getByRole('button', { name: 'Open navigation' }).click();
    const drawer = page.getByRole('dialog', { name: 'Menu' });
    const lastLink = listsSection(drawer).getByRole('link', { name: `${LAST_LIST}, 0 open tasks` });
    await expect(lastLink).toBeAttached();
    const close = drawer.getByRole('button', { name: 'Close' });
    const privacy = drawer.getByRole('link', { name: 'Privacy', exact: true });

    expect(await overflow(drawer)).toBeLessThanOrEqual(0);
    expect(await drawerBodyOverflow(drawer)).toBeLessThanOrEqual(0);
    expect(await overflow(listsList(drawer))).toBeGreaterThan(0);
    await expect(close).toBeInViewport({ ratio: 1 });
    await expect(privacy).toBeInViewport({ ratio: 1 });

    await lastLink.scrollIntoViewIfNeeded();

    await expect(lastLink).toBeInViewport();
    await expect(close).toBeInViewport({ ratio: 1 });
    await expect(privacy).toBeInViewport({ ratio: 1 });
    expect(await overflow(drawer)).toBeLessThanOrEqual(0);
    expect(await drawerBodyOverflow(drawer)).toBeLessThanOrEqual(0);
  });
});
