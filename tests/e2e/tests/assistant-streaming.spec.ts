import { expect, test, type Page } from '@playwright/test';
import { registerAndSignIn } from '../support/users';

/**
 * SPEC 11.13 / 11.16 (issue #111): assistant events stream through nginx one by one, with no nginx config change.
 * `[pause]` makes the scripted model (compose sets `Assistant__UseFakeModel`) send the first part of its answer and
 * then wait until the call is cancelled. So the first `textDelta` can only reach the browser while the stream is still
 * open if nothing on the way holds it back (e.g. compressing the stream): anything that waits for more data or for the
 * end would hold it until the turn's 60 s time limit ends the stream, long after `firstEventTimeoutMs`.
 * An API-level check, the same on every device: desktop project only.
 */
const firstEventTimeoutMs = 20_000;

interface FirstEvents {
  status: number;
  contentType: string | null;
  contentEncoding: string | null;
  /** Everything read before the first complete event (or the time-out). */
  text: string;
  /** The response body ended before the first complete event. */
  ended: boolean;
  /** No complete event within the time limit. */
  timedOut: boolean;
}

interface AssistantEvent {
  type: string;
  text?: string;
}

/**
 * Sends `message` from the page (same origin, so through nginx with the auth cookie), reads the body with a stream
 * reader until the first complete event (a blank line ends it), then aborts the request.
 */
function readFirstEvent(page: Page, message: string): Promise<FirstEvents> {
  return page.evaluate(
    async ({ message, timeoutMs }) => {
      const controller = new AbortController();
      let timedOut = false;
      const timer = setTimeout(() => {
        timedOut = true;
        controller.abort();
      }, timeoutMs);
      const result: FirstEvents = {
        status: 0,
        contentType: null,
        contentEncoding: null,
        text: '',
        ended: false,
        timedOut: false,
      };
      try {
        const response = await fetch('/api/v1/assistant/messages', {
          method: 'POST',
          credentials: 'same-origin',
          headers: { 'Content-Type': 'application/json', Accept: 'text/event-stream' },
          body: JSON.stringify({
            clientMessageId: crypto.randomUUID(),
            message,
            timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone,
          }),
          signal: controller.signal,
        });
        result.status = response.status;
        result.contentType = response.headers.get('Content-Type');
        result.contentEncoding = response.headers.get('Content-Encoding');
        if (!response.ok || !response.body) {
          result.text = await response.text();
          return result;
        }

        const reader = response.body.getReader();
        const decoder = new TextDecoder();
        while (!result.text.includes('\n\n')) {
          const chunk = await reader.read();
          if (chunk.done) {
            result.ended = true;
            break;
          }
          result.text += decoder.decode(chunk.value, { stream: true });
        }
        return result;
      } catch (error) {
        if (timedOut) {
          result.timedOut = true;
          return result;
        }
        throw error;
      } finally {
        clearTimeout(timer);
        // Leaves the stream: nginx closes its connection to the API, which stops the model call.
        controller.abort();
      }
    },
    { message, timeoutMs: firstEventTimeoutMs },
  );
}

function parseEvents(text: string): AssistantEvent[] {
  return text
    .split('\n\n')
    .filter((block) => block.startsWith('data: '))
    .map((block) => JSON.parse(block.slice('data: '.length)) as AssistantEvent);
}

test('assistant events arrive through nginx while the stream is still open', async ({ page, isMobile }) => {
  test.skip(isMobile, 'API-level check, the same on every device');

  await registerAndSignIn(page);
  await page.goto('/today');

  const first = await readFirstEvent(page, 'Hello [pause]');

  expect(first.timedOut, `no event within ${firstEventTimeoutMs} ms: is nginx holding back the stream?`).toBe(false);
  expect(first.status, first.text).toBe(200);
  expect(first.contentType).toMatch(/^text\/event-stream/);
  // The API sends "identity" (ASP.NET's event stream result); nginx must not gzip it (gzip_types).
  expect([null, 'identity'], 'event streams must not be compressed').toContain(first.contentEncoding);
  expect(first.ended, 'the stream ended before its first event arrived').toBe(false);
  const events = parseEvents(first.text);
  expect(events.length).toBeGreaterThan(0);
  expect(events[0]?.type).toBe('textDelta');
  expect(events[0]?.text).toBeTruthy();
  expect(events.map((event) => event.type)).not.toContain('done');

  // Leaving ended the turn (Interrupted), so it doesn't block the next message.
  await expect
    .poll(
      async () => {
        const response = await page.request.get('/api/v1/assistant/conversation');
        expect(response.status(), 'GET /assistant/conversation').toBe(200);
        const { turns } = (await response.json()) as { turns: { status: string }[] };
        return turns.at(-1)?.status;
      },
      { message: 'the left turn should end', timeout: 20_000 },
    )
    .toBe('interrupted');

  const next = await page.request.post('/api/v1/assistant/messages', {
    data: { clientMessageId: crypto.randomUUID(), message: 'Hello', timeZone: 'Europe/Paris' },
  });
  expect(next.status(), 'a second send after leaving').toBe(200);
  expect(parseEvents(await next.text()).at(-1)?.type).toBe('done');
});
