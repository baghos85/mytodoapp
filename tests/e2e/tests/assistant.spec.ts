import { expect, test, type Page } from '@playwright/test';
import { createInboxTask } from '../support/api';
import { listLink, openListsPage, openView, pageHeading, taskCheckbox } from '../support/app';
import { expectNoSeriousA11yViolations } from '../support/axe';
import { registerAndSignIn } from '../support/users';

/**
 * Assistant journeys (SPEC 11.14, 11.16; issue #114) with the scripted model: compose sets
 * `Assistant__UseFakeModel`, so every user may use the assistant and the message text picks the script
 * (`ScriptedChatClient`): `add <title> today` asks for `create_task`, `[pause]` sends half an answer and waits,
 * `[busy]` fails before any output, `delete <taskId>` asks for `delete_task` (the server shows the confirmation
 * card), anything else is a short answer. Axe runs on each state of the page.
 * Events arriving one by one through nginx: `assistant-streaming.spec.ts`.
 */

const ANSWER = 'Hello from the scripted assistant.';
/** The first of the two parts the scripted model streams `ANSWER` in. */
const FIRST_PART = ANSWER.slice(0, Math.floor(ANSWER.length / 2));
const NOT_FINISHED = 'This answer was not finished.';
const EMPTY = 'Ask me in your own words to see, add, change or complete your tasks.';
const OFFLINE = "You're offline. You need a connection to use the assistant.";

const main = (page: Page) => page.getByRole('main');
const field = (page: Page) => main(page).getByRole('textbox', { name: 'Message' });
const conversation = (page: Page) => main(page).getByRole('region', { name: 'Conversation' });
const button = (page: Page, name: string) => main(page).getByRole('button', { name, exact: true });

async function openAssistant(page: Page): Promise<void> {
  await registerAndSignIn(page);
  await page.goto('/assistant');
  await expect(pageHeading(page, 'Assistant')).toBeVisible();
  await expect(conversation(page).getByText(EMPTY)).toBeVisible();
}

/** Types `message` and sends it with Enter. */
async function send(page: Page, message: string): Promise<void> {
  await field(page).fill(message);
  await field(page).press('Enter');
}

/** Sends `message` and waits until its whole answer is shown and Send is back. */
async function sendAndWaitForAnswer(page: Page, message: string, answer: string): Promise<void> {
  await send(page, message);
  await expect(conversation(page).getByText(answer, { exact: true })).toBeVisible();
  await expect(button(page, 'Send')).toBeVisible();
}

test('add a task by chat: the action line is shown and the task is in Today', async ({ page }) => {
  await openAssistant(page);

  await sendAndWaitForAnswer(page, 'add Buy bread today', 'Done.');
  await expect(conversation(page).getByText('Added a task', { exact: true })).toBeVisible();
  // Focus stays in the field (SPEC 11.14); the draft was cleared when the API accepted it.
  await expect(field(page)).toBeFocused();
  await expect(field(page)).toHaveValue('');
  await expectNoSeriousA11yViolations(page);

  await openView(page, 'Today');
  const todaySection = page.getByRole('region', { name: 'Today', exact: true });
  await expect(todaySection.getByRole('checkbox', { name: 'Buy bread', exact: true })).not.toBeChecked();
});

test('Stop ends the answer; the turn is kept as not finished and the next message is answered', async ({
  page,
}) => {
  await openAssistant(page);

  await test.step('while answering: partial text and Stop', async () => {
    await send(page, 'Hello [pause]');
    await expect(conversation(page).getByText(FIRST_PART, { exact: true })).toBeVisible();
    await expect(button(page, 'Stop')).toBeVisible();
    await expectNoSeriousA11yViolations(page);
  });

  await test.step('Stop: Send is back, no error, and the stored turn is not finished', async () => {
    await button(page, 'Stop').click();
    await expect(button(page, 'Send')).toBeVisible();
    await expect(main(page).getByRole('alert')).toHaveCount(0);
    // The server saves the stopped turn as `interrupted`; the page refetches while it still says `running`.
    await expect(conversation(page).getByText(NOT_FINISHED, { exact: true })).toBeVisible({
      timeout: 20_000,
    });
    await expect(conversation(page).getByText(FIRST_PART, { exact: true })).toBeVisible();
  });

  await test.step('the next message is answered', async () => {
    await sendAndWaitForAnswer(page, 'Hello', ANSWER);
  });
});

test('a failed answer shows the error and stays in the conversation as not finished', async ({ page }) => {
  await openAssistant(page);

  await send(page, 'Hello [busy]');
  const alert = main(page).getByRole('alert');
  await expect(alert).toContainText('The assistant is busy');
  await expect(alert).toContainText('Please try again in a minute.');
  await expect(conversation(page).getByText(NOT_FINISHED, { exact: true })).toBeVisible();
  await expect(button(page, 'Send')).toBeVisible();
  await expectNoSeriousA11yViolations(page);
});

test('clear the conversation: Cancel keeps it, Clear empties it, also after a reload', async ({ page }) => {
  await openAssistant(page);
  await sendAndWaitForAnswer(page, 'Hello', ANSWER);
  const dialog = page.getByRole('dialog', { name: 'Clear the conversation?' });

  await test.step('Cancel keeps the conversation', async () => {
    await button(page, 'Clear conversation').click();
    await expect(dialog).toBeVisible();
    await expectNoSeriousA11yViolations(page);
    await dialog.getByRole('button', { name: 'Cancel' }).click();
    await expect(dialog).toBeHidden();
    await expect(conversation(page).getByText(ANSWER, { exact: true })).toBeVisible();
  });

  await test.step('Clear empties it; focus moves to the field', async () => {
    await button(page, 'Clear conversation').click();
    await dialog.getByRole('button', { name: 'Clear', exact: true }).click();
    await expect(dialog).toBeHidden();
    await expect(conversation(page).getByText(EMPTY)).toBeVisible();
    await expect(conversation(page).getByText(ANSWER, { exact: true })).toHaveCount(0);
    await expect(button(page, 'Clear conversation')).toBeDisabled();
    await expect(field(page)).toBeFocused();
  });

  await test.step('still empty after a reload (cleared on the server)', async () => {
    await page.reload();
    await expect(pageHeading(page, 'Assistant')).toBeVisible();
    await expect(conversation(page).getByText(EMPTY)).toBeVisible();
  });
});

test('offline: the field and buttons are disabled with the reason; online again the chat works', async ({
  page,
  context,
}) => {
  await openAssistant(page);
  await sendAndWaitForAnswer(page, 'Hello', ANSWER);

  await test.step('offline', async () => {
    await context.setOffline(true);
    await expect(field(page)).toBeDisabled();
    // The reason is shown under the field and describes Send.
    await expect(button(page, 'Send')).toBeDisabled();
    await expect(button(page, 'Send')).toHaveAccessibleDescription(OFFLINE);
    await expect(button(page, 'Clear conversation')).toBeDisabled();
    // The conversation stays on screen.
    await expect(conversation(page).getByText(ANSWER, { exact: true })).toBeVisible();
    await expectNoSeriousA11yViolations(page);
  });

  await test.step('online again', async () => {
    await context.setOffline(false);
    await expect(field(page)).toBeEnabled();
    await expect(button(page, 'Send')).not.toHaveAccessibleDescription(OFFLINE);
    await expect(button(page, 'Clear conversation')).toBeEnabled();
    await send(page, 'Hello again');
    await expect(conversation(page).getByText(ANSWER, { exact: true })).toHaveCount(2);
    await expect(button(page, 'Send')).toBeVisible();
  });
});

/**
 * Asks the scripted model to delete `title` (`delete <taskId>`) and waits for the card (SPEC 11.6): its
 * summary is written by the server, e.g. `Delete "Buy milk" (Inbox)?`. Focus is still in the field.
 */
async function askToDelete(page: Page, taskId: string, title: string) {
  const summary = `Delete "${title}" (Inbox)?`;
  await sendAndWaitForAnswer(page, `delete ${taskId}`, 'Done.');
  const card = conversation(page).getByRole('group', { name: summary, exact: true });
  await expect(card).toBeVisible();
  await expect(field(page)).toBeFocused();
  return {
    card,
    // The Delete button's name is the summary without its question mark (it holds the title).
    deleteButton: card.getByRole('button', { name: summary.replace(/\?$/, ''), exact: true }),
    cancelButton: card.getByRole('button', { name: 'Cancel', exact: true }),
  };
}

/** The Inbox on `/lists` shows `openTasks` open tasks, and its page shows `title` only if one is left. */
async function expectInbox(page: Page, isMobile: boolean, title: string, openTasks: 0 | 1): Promise<void> {
  await openListsPage(page, isMobile);
  await listLink(main(page), 'Inbox', openTasks).click();
  await expect(pageHeading(page, 'Inbox')).toBeVisible();
  await expect(taskCheckbox(page, title)).toHaveCount(openTasks);
}

test('delete by chat, confirmed with the keyboard: the task is deleted', async ({ page, isMobile }) => {
  await openAssistant(page);
  const task = await createInboxTask(page.request, 'Buy milk');
  const { card, deleteButton, cancelButton } = await askToDelete(page, task.id, 'Buy milk');

  await test.step('the card asks first and deletes nothing yet', async () => {
    await expectNoSeriousA11yViolations(page);
    expect((await page.request.get(`/api/v1/tasks/${task.id}`)).status()).toBe(200);
  });

  await test.step('keyboard: Shift+Tab from the field reaches Cancel, then Delete; Enter deletes', async () => {
    await page.keyboard.press('Shift+Tab');
    await expect(cancelButton).toBeFocused();
    await page.keyboard.press('Shift+Tab');
    await expect(deleteButton).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(card).toBeHidden();
    await expect(field(page)).toBeFocused();
  });

  await test.step('the task is gone (the existing DELETE /tasks/{id})', async () => {
    expect((await page.request.get(`/api/v1/tasks/${task.id}`)).status()).toBe(404);
    await expectInbox(page, isMobile, 'Buy milk', 0);
  });
});

test('delete by chat, cancelled with the keyboard: the task stays', async ({ page, isMobile }) => {
  await openAssistant(page);
  const task = await createInboxTask(page.request, 'Call the bank');
  const { card, cancelButton } = await askToDelete(page, task.id, 'Call the bank');

  await test.step('keyboard: Shift+Tab to Cancel, Enter closes the card', async () => {
    await page.keyboard.press('Shift+Tab');
    await expect(cancelButton).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(card).toBeHidden();
    await expect(field(page)).toBeFocused();
    await expectNoSeriousA11yViolations(page);
  });

  await test.step('the task still exists', async () => {
    expect((await page.request.get(`/api/v1/tasks/${task.id}`)).status()).toBe(200);
    await expectInbox(page, isMobile, 'Call the bank', 1);
  });
});
