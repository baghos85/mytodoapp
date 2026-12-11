import { API_TIMEOUT_MS, apiFetch, getApiBaseUrl } from '../../shared/api/client';
import {
  ApiError,
  NetworkError,
  toProblemDetails,
  UnexpectedResponseError,
} from '../../shared/api/errors';
import { reportNetworkFailure, reportNetworkSuccess } from '../../shared/lib/connectivity';
import { parseAssistantEvent, SseParser } from './sse';
import type {
  AssistantEvent,
  AssistantStatusDto,
  ConversationDto,
  SendMessageRequest,
  StreamEnd,
} from './types';

/** `GET /assistant/status` (SPEC 11.4, endpoint 25): may I use it, how much is left. */
export function getAssistantStatus(signal?: AbortSignal): Promise<AssistantStatusDto> {
  return apiFetch<AssistantStatusDto>('/assistant/status', { signal });
}

/** `GET /assistant/conversation` (endpoint 23): my stored turns, oldest first. */
export function getConversation(signal?: AbortSignal): Promise<ConversationDto> {
  return apiFetch<ConversationDto>('/assistant/conversation', { signal });
}

/** `DELETE /assistant/conversation` (endpoint 24): `204`; `409` while a turn is running. */
export function clearConversation(): Promise<undefined> {
  return apiFetch<undefined>('/assistant/conversation', { method: 'DELETE' });
}

export interface SendMessageOptions {
  /** Called for each known event, in order, as it arrives. */
  onEvent: (event: AssistantEvent) => void;
  /** Called once the API accepted the message (`200`, the stream starts): the turn is stored. */
  onOpen?: () => void;
  /** Stop: aborts the request; the returned promise then rejects with the abort reason. */
  signal?: AbortSignal;
  /** Give up when no response (headers) arrived for this long (SPEC 11.13: 90 s without any byte). */
  firstByteTimeoutMs?: number;
}

/** The caller's abort as an `Error` (by default a `DOMException` named `AbortError`). */
function abortReason(signal: AbortSignal): Error {
  return signal.reason instanceof Error
    ? signal.reason
    : new DOMException('The request was aborted.', 'AbortError');
}

/** `true` for the caller's own abort (Stop, leaving the page), not a failure. */
export function isAbortError(error: unknown): boolean {
  return (
    typeof error === 'object' && error !== null && 'name' in error && error.name === 'AbortError'
  );
}

async function readProblem(response: Response): Promise<unknown> {
  const type = response.headers.get('Content-Type') ?? '';
  if (!type.includes('json')) return undefined;
  try {
    return await response.json();
  } catch {
    return undefined;
  }
}

/**
 * `POST /assistant/messages` (SPEC 11.4 endpoint 22, 11.5, 11.14): sends one message and reads the answer's
 * `text/event-stream` with a reader, next to `apiFetch` (which reads whole JSON bodies).
 *
 * - Resolves with how the stream ended: `done`, `error` (an `error` event, already passed to `onEvent`), or
 *   `lost` (the body ended or broke without either; the turn is stored, so the caller loads the conversation).
 *   Reading stops at the first `done` or `error`.
 * - Rejects like `apiFetch`: `ApiError` for a non-2xx answer (ProblemDetails incl. `code` / `resetsAt`, so the
 *   global `401` handling works), `NetworkError` when no response came (or no byte within the time limit),
 *   `UnexpectedResponseError` for a `200` that is not an event stream, and the caller's own abort unchanged.
 */
export async function sendMessage(
  request: SendMessageRequest,
  { onEvent, onOpen, signal, firstByteTimeoutMs = API_TIMEOUT_MS }: SendMessageOptions,
): Promise<StreamEnd> {
  const controller = new AbortController();
  let timedOut = false;
  let timer: ReturnType<typeof setTimeout> | undefined = setTimeout(() => {
    timedOut = true;
    controller.abort();
  }, firstByteTimeoutMs);
  const stopTimer = () => {
    clearTimeout(timer);
    timer = undefined;
  };
  const abortFromCaller = () => controller.abort(signal?.reason);
  if (signal?.aborted) abortFromCaller();
  else signal?.addEventListener('abort', abortFromCaller, { once: true });

  try {
    let response: Response;
    try {
      response = await fetch(`${getApiBaseUrl()}/assistant/messages`, {
        method: 'POST',
        headers: { Accept: 'text/event-stream', 'Content-Type': 'application/json' },
        body: JSON.stringify(request),
        credentials: 'same-origin',
        signal: controller.signal,
      });
    } catch (error) {
      if (timedOut) throw new NetworkError('timeout', { cause: error });
      if (signal?.aborted) throw error;
      reportNetworkFailure();
      throw new NetworkError('network', { cause: error });
    }
    reportNetworkSuccess();
    // Stopped while the response came: the same as a Stop before it (the caller keeps the message's id).
    if (signal?.aborted) throw abortReason(signal);
    // The headers are the first bytes (SPEC 11.13: 90 s without any byte): from here on the turn is stored
    // and only Stop or a cut connection end the stream.
    stopTimer();

    if (!response.ok) {
      throw new ApiError(response.status, toProblemDetails(await readProblem(response)));
    }
    const contentType = response.headers.get('Content-Type');
    if (!response.body || !contentType?.includes('text/event-stream')) {
      throw new UnexpectedResponseError(response.status, contentType);
    }

    onOpen?.();
    const reader = response.body.getReader();
    // Stop or the time limit: end a pending read at once, whatever the body's source does with the abort.
    const cancelReader = () => void reader.cancel().catch(() => undefined);
    if (controller.signal.aborted) cancelReader();
    else controller.signal.addEventListener('abort', cancelReader, { once: true });
    const decoder = new TextDecoder();
    let end: StreamEnd | undefined;
    const parser = new SseParser((data) => {
      const event = parseAssistantEvent(data);
      if (!event || end) return;
      if (event.type === 'done' || event.type === 'error') end = event.type;
      onEvent(event);
    });

    try {
      while (!end) {
        const { done, value } = await reader.read();
        if (done) break;
        parser.push(decoder.decode(value, { stream: true }));
      }
    } catch {
      // Cut off (network, proxy): the turn was stored when the `200` came.
      // A Stop is rethrown below.
    } finally {
      parser.end();
      controller.signal.removeEventListener('abort', cancelReader);
      if (end) cancelReader();
    }
    if (!end && signal?.aborted) throw abortReason(signal);
    return end ?? 'lost';
  } finally {
    stopTimer();
    signal?.removeEventListener('abort', abortFromCaller);
  }
}
