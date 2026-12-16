import { expect, test, type Locator, type Page } from '@playwright/test';
import {
  anyListLink,
  openListsPage,
  pageHeading,
  quickAdd,
  taskCheckbox,
  taskRow,
  taskTitleButton,
} from '../support/app';
import { expectNoSeriousA11yViolations } from '../support/axe';
import { registerAndSignIn } from '../support/users';

// Issue #165 (SPEC 6.3, 5.4, ADR-037): task times and durations, and the "Add to Google Calendar" link.
// The browser's time zone (Europe/Paris) and locale (en-GB) are pinned in `playwright.config.ts`, so the
// time labels are "09:30"-style and `ctz` is always `Europe/Paris`. Dates come from the app itself (quick
// add = today, read back from the dialog), never from the test machine's clock.

const TIME_ZONE = 'Europe/Paris';
const GOOGLE_RENDER_URL = 'https://calendar.google.com/calendar/render';

test.beforeEach(async ({ page }) => {
  // The tests only read the link's `href`; if anything ever followed it, Google is never contacted.
  await page.route('https://calendar.google.com/**', (route) => route.abort());
  await registerAndSignIn(page);
  await page.goto('/today');
  await expect(pageHeading(page, 'Today')).toBeVisible();
});

function todaySection(page: Page): Locator {
  return page.getByRole('region', { name: 'Today', exact: true });
}

function editDialog(page: Page): Locator {
  return page.getByRole('dialog', { name: 'Edit task' });
}

/** Opens a task's dialog, sets its time (30 min is preselected) and, if given, another duration; saves. */
async function setTime(page: Page, title: string, time: string, durationLabel?: string): Promise<void> {
  await taskTitleButton(page, title).click();
  const dialog = editDialog(page);
  const timeField = dialog.getByLabel('Time (optional)');
  const duration = dialog.getByRole('combobox', { name: 'Duration' });
  await expect(timeField).toBeEnabled();
  await expect(duration).toBeDisabled();

  await timeField.fill(time);
  // Choosing a time while there is none preselects 30 min (SPEC 6.3, owner Q2).
  await expect(duration).toBeEnabled();
  await expect(duration).toHaveValue('30');
  if (durationLabel) await duration.selectOption({ label: durationLabel });

  await dialog.getByRole('button', { name: 'Save' }).click();
  await expect(dialog).toBeHidden();
}

/** The `YYYYMMDD` form of a `YYYY-MM-DD` date, plus `days` (calendar arithmetic, no time zone). */
function compactDate(isoDate: string, days = 0): string {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(isoDate);
  if (!match) throw new Error(`Not a YYYY-MM-DD date: ${isoDate}`);
  const date = new Date(Date.UTC(Number(match[1]), Number(match[2]) - 1, Number(match[3]) + days));
  return date.toISOString().slice(0, 10).replaceAll('-', '');
}

/** Opens a task's dialog and returns its saved due date (`YYYY-MM-DD`) and its Google link. */
async function openGoogleLink(page: Page, title: string): Promise<{ dueDate: string; href: URL }> {
  await taskTitleButton(page, title).click();
  const dialog = editDialog(page);
  const dueDate = await dialog.getByLabel('Due date').inputValue();
  expect(dueDate).toMatch(/^\d{4}-\d{2}-\d{2}$/);

  const link = dialog.getByRole('link', { name: 'Add to Google Calendar (opens in a new tab)' });
  await expect(link).toBeVisible();
  await expect(link).toHaveAttribute('target', '_blank');
  await expect(link).toHaveAttribute('rel', 'noopener noreferrer');
  const href = await link.getAttribute('href');
  if (!href) throw new Error('The "Add to Google Calendar" link has no href.');
  return { dueDate, href: new URL(href) };
}

test('a time and a duration show in Today, and timed tasks come first within the day', async ({ page }) => {
  await test.step('quick add three tasks for today: no time yet, in the order added', async () => {
    await quickAdd(page, 'Read the news');
    await quickAdd(page, 'Team meeting');
    await quickAdd(page, 'Morning run');
    await expect(todaySection(page).getByRole('listitem')).toHaveText([
      /Read the news/,
      /Team meeting/,
      /Morning run/,
    ]);
  });

  await test.step('give "Team meeting" 14:00 for 1 h and "Morning run" 07:15 (30 min preselected)', async () => {
    await setTime(page, 'Team meeting', '14:00', '1 h');
    await setTime(page, 'Morning run', '07:15');
  });

  await test.step('timed tasks first, by time; then the untimed one', async () => {
    await expect(todaySection(page).getByRole('listitem')).toHaveText([
      /Morning run/,
      /Team meeting/,
      /Read the news/,
    ]);
  });

  await test.step('the rows show the time and duration (en-GB), with one spoken text', async () => {
    const meeting = taskRow(todaySection(page), 'Team meeting');
    await expect(meeting.getByText('14:00 · 1 h', { exact: true })).toBeVisible();
    await expect(meeting.getByText('at 14:00 for 1 hour', { exact: true })).toBeAttached();

    const run = taskRow(todaySection(page), 'Morning run');
    await expect(run.getByText('07:15 · 30 min', { exact: true })).toBeVisible();
    await expect(run.getByText('at 07:15 for 30 minutes', { exact: true })).toBeAttached();

    const untimed = taskRow(todaySection(page), 'Read the news');
    await expect(untimed.getByText(/^at \d/)).toHaveCount(0);
  });

  await test.step('the dialog shows the saved time and duration', async () => {
    await taskTitleButton(page, 'Team meeting').click();
    const dialog = editDialog(page);
    await expect(dialog.getByLabel('Time (optional)')).toHaveValue('14:00');
    await expect(dialog.getByRole('combobox', { name: 'Duration' })).toHaveValue('60');
    await dialog.getByRole('button', { name: 'Cancel' }).click();
    await expect(dialog).toBeHidden();
  });
});

test('clearing the date also clears the time and the duration', async ({ page, isMobile }) => {
  await quickAdd(page, 'Dentist');
  await setTime(page, 'Dentist', '09:30', '45 min');
  await expect(taskRow(todaySection(page), 'Dentist').getByText('09:30 · 45 min')).toBeVisible();

  await test.step('"Clear date" empties and disables Time and Duration, with their reasons', async () => {
    await taskTitleButton(page, 'Dentist').click();
    const dialog = editDialog(page);
    await dialog.getByRole('button', { name: 'Clear date' }).click();

    await expect(dialog.getByLabel('Due date')).toHaveValue('');
    const timeField = dialog.getByLabel('Time (optional)');
    await expect(timeField).toHaveValue('');
    await expect(timeField).toBeDisabled();
    await expect(timeField).toHaveAccessibleDescription('Add a due date to set a time.');
    const duration = dialog.getByRole('combobox', { name: 'Duration' });
    await expect(duration).toHaveValue('');
    await expect(duration).toBeDisabled();
    await expect(duration).toHaveAccessibleDescription('Add a time to set a duration.');
    // Undated, so there is nothing to add to a calendar (the link uses the saved task until Save).
    await dialog.getByRole('button', { name: 'Save' }).click();
    await expect(dialog).toBeHidden();
  });

  await test.step('the task leaves Today', async () => {
    await expect(taskCheckbox(page, 'Dentist')).toHaveCount(0);
    await expect(page.getByText('Nothing due today. Enjoy your day!')).toBeVisible();
  });

  await test.step('in the Inbox it has no date, time or duration, and no Google link', async () => {
    await openListsPage(page, isMobile);
    await anyListLink(page.getByRole('main'), 'Inbox').click();
    await expect(pageHeading(page, 'Inbox')).toBeVisible();
    const row = taskRow(page.getByRole('main'), 'Dentist');
    await expect(row).toBeVisible();
    await expect(row.getByText(/^at \d/)).toHaveCount(0);

    await taskTitleButton(page, 'Dentist').click();
    const dialog = editDialog(page);
    await expect(dialog.getByLabel('Due date')).toHaveValue('');
    await expect(dialog.getByLabel('Time (optional)')).toHaveValue('');
    await expect(dialog.getByRole('combobox', { name: 'Duration' })).toHaveValue('');
    await expect(dialog.getByRole('link', { name: /Add to Google Calendar/ })).toHaveCount(0);
  });
});

test('"Add to Google Calendar" links a time block for a timed task, all-day otherwise', async ({ page }) => {
  await quickAdd(page, 'Lunch & catch-up');
  await quickAdd(page, 'Pay rent');
  await setTime(page, 'Lunch & catch-up', '12:30', '1 h 30 min');

  await test.step('timed: start and end as local wall-clock times without Z, with ctz', async () => {
    const { dueDate, href } = await openGoogleLink(page, 'Lunch & catch-up');
    const day = compactDate(dueDate);

    expect(`${href.origin}${href.pathname}`).toBe(GOOGLE_RENDER_URL);
    expect([...href.searchParams.keys()]).toEqual(['action', 'text', 'dates', 'ctz']);
    expect(href.searchParams.get('action')).toBe('TEMPLATE');
    expect(href.searchParams.get('text')).toBe('Lunch & catch-up');
    expect(href.searchParams.get('dates')).toMatch(/^\d{8}T\d{6}\/\d{8}T\d{6}$/);
    expect(href.searchParams.get('dates')).toBe(`${day}T123000/${day}T140000`);
    expect(href.searchParams.get('ctz')).toBe(TIME_ZONE);
    // URL-encoded with URLSearchParams (SPEC 6.3): "&" in the title, "/" in dates, spaces as "+".
    expect(href.search).toContain('text=Lunch+%26+catch-up');
    expect(href.search).toContain(`dates=${day}T123000%2F${day}T140000`);
    expect(href.search).toContain('ctz=Europe%2FParis');

    await editDialog(page).getByRole('button', { name: 'Cancel' }).click();
    await expect(editDialog(page)).toBeHidden();
  });

  await test.step('all-day: the due date and the next day (exclusive end), with ctz', async () => {
    const { dueDate, href } = await openGoogleLink(page, 'Pay rent');

    expect(`${href.origin}${href.pathname}`).toBe(GOOGLE_RENDER_URL);
    expect(href.searchParams.get('action')).toBe('TEMPLATE');
    expect(href.searchParams.get('text')).toBe('Pay rent');
    expect(href.searchParams.get('dates')).toMatch(/^\d{8}\/\d{8}$/);
    expect(href.searchParams.get('dates')).toBe(`${compactDate(dueDate)}/${compactDate(dueDate, 1)}`);
    expect(href.searchParams.get('ctz')).toBe(TIME_ZONE);
    // No notes go to Google (owner Q11).
    expect(href.searchParams.has('details')).toBe(false);
  });
});

test('the task dialog with time and duration has no serious accessibility violations', async ({ page }) => {
  await quickAdd(page, 'Accessible timed task');

  await taskTitleButton(page, 'Accessible timed task').click();
  const dialog = editDialog(page);
  await expect(dialog.getByRole('combobox', { name: 'List' })).toBeEnabled();

  await test.step('time set, duration enabled', async () => {
    await dialog.getByLabel('Time (optional)').fill('10:00');
    await expect(dialog.getByRole('combobox', { name: 'Duration' })).toBeEnabled();
    await expectNoSeriousA11yViolations(page);
  });

  await test.step('saved: time, duration and the Google link', async () => {
    await dialog.getByRole('button', { name: 'Save' }).click();
    await expect(dialog).toBeHidden();
    await taskTitleButton(page, 'Accessible timed task').click();
    await expect(dialog.getByLabel('Time (optional)')).toHaveValue('10:00');
    await expect(
      dialog.getByRole('link', { name: 'Add to Google Calendar (opens in a new tab)' }),
    ).toBeVisible();
    await expectNoSeriousA11yViolations(page);
  });

  await test.step('date cleared: Time and Duration disabled with their reasons', async () => {
    await dialog.getByRole('button', { name: 'Clear date' }).click();
    await expect(dialog.getByLabel('Time (optional)')).toBeDisabled();
    await expectNoSeriousA11yViolations(page);
  });
});
