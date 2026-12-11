import type {
  AssistantEvent,
  AssistantStatusDto,
  AssistantTurnDto,
} from '../features/assistant/types';

/** One event as the API writes it (SPEC 11.5): a `data:` line of JSON and a blank line. */
export function sseEvent(event: AssistantEvent | Record<string, unknown>): string {
  return `data: ${JSON.stringify(event)}\n\n`;
}

/** A `200` event stream with exactly these pieces of text, then the end of the body. */
export function streamResponse(pieces: (string | Uint8Array)[]): Response {
  const encoder = new TextEncoder();
  return new Response(
    new ReadableStream<Uint8Array>({
      start(controller) {
        for (const piece of pieces) {
          controller.enqueue(typeof piece === 'string' ? encoder.encode(piece) : piece);
        }
        controller.close();
      },
    }),
    { status: 200, headers: { 'Content-Type': 'text/event-stream' } },
  );
}

/**
 * An event stream the test writes to while the client reads it: `send` an event, then `close` (end of the
 * body) or `fail` (connection cut). `response` is created once and can be returned by one stub call.
 */
export function liveStream() {
  const encoder = new TextEncoder();
  let controller!: ReadableStreamDefaultController<Uint8Array>;
  let cancelled = false;
  const response = new Response(
    new ReadableStream<Uint8Array>({
      start(c) {
        controller = c;
      },
      cancel() {
        cancelled = true;
      },
    }),
    { status: 200, headers: { 'Content-Type': 'text/event-stream' } },
  );
  return {
    response,
    send: (event: AssistantEvent) => {
      if (!cancelled) controller.enqueue(encoder.encode(sseEvent(event)));
    },
    sendText: (text: string) => {
      if (!cancelled) controller.enqueue(encoder.encode(text));
    },
    close: () => {
      if (!cancelled) controller.close();
    },
    fail: () => {
      if (!cancelled) controller.error(new TypeError('network error'));
    },
    /** The client cancelled its reader (Stop, or after the last event). */
    isCancelled: () => cancelled,
  };
}

export const availableStatus: AssistantStatusDto = {
  available: true,
  usedPercent: 12,
  limitReached: null,
  resetsAt: '2027-01-01T00:00:00Z',
};

export const notAvailableStatus: AssistantStatusDto = {
  available: false,
  usedPercent: 0,
  limitReached: null,
  resetsAt: null,
};

let turnNumber = 0;

/** A stored, completed turn; override any field. */
export function turn(fields: Partial<AssistantTurnDto> = {}): AssistantTurnDto {
  turnNumber += 1;
  const n = String(turnNumber).padStart(12, '0');
  return {
    id: `01900000-0000-7000-8000-${n}`,
    clientMessageId: `01900000-0000-7000-9000-${n}`,
    userText: 'Hello',
    assistantText: 'Hi! How can I help?',
    actionsDone: [],
    status: 'completed',
    confirmation: null,
    createdAt: '2026-12-11T09:30:00.000Z',
    ...fields,
  };
}
