import type { AssistantEvent } from './types';

/**
 * Minimal `text/event-stream` parser (SSE, as `EventSource` would read it) for the assistant's stream
 * (SPEC 11.5): `fetch` is needed because the request is a `POST`, which `EventSource` can't send.
 *
 * Text is pushed in any pieces, so a line or an event may be split anywhere, also between `\r` and `\n`.
 * Lines end with `\n`, `\r\n` or `\r`. `data:` lines (one optional space after the colon) are collected and
 * joined with `\n`; a blank line ends the event and passes its data on. Comments (`:`) and other fields
 * (`event:`, `id:`, `retry:`) are ignored: the API sends none. An event without data is skipped, and so is
 * an unfinished event when the stream ends (as `EventSource` does).
 */
export class SseParser {
  private buffer = '';
  private data: string[] = [];
  /** The last piece ended with `\r`: a `\n` at the start of the next one belongs to that line end. */
  private skipLineFeed = false;
  private readonly onData: (data: string) => void;

  constructor(onData: (data: string) => void) {
    this.onData = onData;
  }

  /** Adds decoded text; complete events are passed to `onData` at once, in order. */
  push(text: string): void {
    // An empty piece (e.g. an empty chunk) must not forget a `\r` that may still be followed by `\n`.
    if (text === '') return;
    let piece = text;
    if (this.skipLineFeed && piece.startsWith('\n')) piece = piece.slice(1);
    this.skipLineFeed = false;
    this.buffer += piece;

    const lineEnd = /\r\n|\r|\n/g;
    let start = 0;
    for (let match = lineEnd.exec(this.buffer); match; match = lineEnd.exec(this.buffer)) {
      this.processLine(this.buffer.slice(start, match.index));
      start = match.index + match[0].length;
      if (match[0] === '\r' && start === this.buffer.length) this.skipLineFeed = true;
    }
    this.buffer = this.buffer.slice(start);
  }

  /** The stream ended: an unfinished line or event is dropped. */
  end(): void {
    this.buffer = '';
    this.data = [];
    this.skipLineFeed = false;
  }

  private processLine(line: string): void {
    if (line === '') {
      if (this.data.length > 0) {
        const data = this.data.join('\n');
        this.data = [];
        this.onData(data);
      }
      return;
    }
    if (line.startsWith(':')) return;

    const colon = line.indexOf(':');
    const field = colon === -1 ? line : line.slice(0, colon);
    if (field !== 'data') return;
    let value = colon === -1 ? '' : line.slice(colon + 1);
    if (value.startsWith(' ')) value = value.slice(1);
    this.data.push(value);
  }
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

/**
 * Reads one event's JSON (SPEC 11.5). Returns `null` for anything that isn't a known, well-formed event
 * (unknown `type`, a missing field, invalid JSON): clients ignore unknown types. Unknown fields are dropped.
 */
export function parseAssistantEvent(data: string): AssistantEvent | null {
  let value: unknown;
  try {
    value = JSON.parse(data);
  } catch {
    return null;
  }
  if (!isRecord(value)) return null;
  const str = (key: string): string | undefined =>
    typeof value[key] === 'string' ? value[key] : undefined;

  switch (value.type) {
    case 'textDelta': {
      const text = str('text');
      return text === undefined ? null : { type: 'textDelta', text };
    }
    case 'toolCalled': {
      const tool = str('tool');
      const status = str('status');
      if (tool === undefined || (status !== 'succeeded' && status !== 'failed')) return null;
      return { type: 'toolCalled', tool, status };
    }
    case 'dataChanged': {
      const resources = Array.isArray(value.resources)
        ? value.resources.filter((r): r is string => typeof r === 'string')
        : [];
      return { type: 'dataChanged', resources };
    }
    case 'confirmationRequired': {
      const taskId = str('taskId');
      const summary = str('summary');
      if (str('action') !== 'deleteTask' || taskId === undefined || summary === undefined) {
        return null;
      }
      return { type: 'confirmationRequired', action: 'deleteTask', taskId, summary };
    }
    case 'error':
      return { type: 'error', title: str('title') ?? '', detail: str('detail') ?? '' };
    case 'done':
      return { type: 'done', turnId: str('turnId') ?? '' };
    default:
      return null;
  }
}
