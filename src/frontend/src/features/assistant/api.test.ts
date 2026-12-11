import { afterEach, describe, expect, it, vi } from 'vitest';
import { API_TIMEOUT_MS } from '../../shared/api/client';
import { ApiError, NetworkError, UnexpectedResponseError } from '../../shared/api/errors';
import { isOnline, reportNetworkSuccess } from '../../shared/lib/connectivity';
import { liveStream, sseEvent, streamResponse } from '../../test/assistantApi';
import { json, noContent, problem, stubFetch } from '../../test/fetchStub';
import {
  clearConversation,
  getAssistantStatus,
  getConversation,
  isAbortError,
  sendMessage,
} from './api';
import type { AssistantEvent, SendMessageRequest } from './types';

const SEND = 'POST /assistant/messages';

const request: SendMessageRequest = {
  clientMessageId: '01900000-0000-7000-8000-000000000002',
  message: 'Add buy milk',
  timeZone: 'Europe/Paris',
};

function send(options: { signal?: AbortSignal; firstByteTimeoutMs?: number } = {}) {
  const events: AssistantEvent[] = [];
  const result = sendMessage(request, { onEvent: (e) => events.push(e), ...options });
  return { events, result };
}

afterEach(() => {
  vi.useRealTimers();
  reportNetworkSuccess();
});

describe('assistant api', () => {
  it('GetAssistantStatus_Ok_ReturnsStatus', async () => {
    const status = { available: true, usedPercent: 12, limitReached: null, resetsAt: null };
    stubFetch({ 'GET /assistant/status': () => json(status) });
    await expect(getAssistantStatus()).resolves.toEqual(status);
  });

  it('GetConversation_Ok_ReturnsTurns', async () => {
    stubFetch({ 'GET /assistant/conversation': () => json({ turns: [] }) });
    await expect(getConversation()).resolves.toEqual({ turns: [] });
  });

  it('ClearConversation_NoContent_Resolves', async () => {
    const api = stubFetch({ 'DELETE /assistant/conversation': () => noContent() });
    await expect(clearConversation()).resolves.toBeUndefined();
    expect(api.callsTo('DELETE /assistant/conversation')).toHaveLength(1);
  });

  it('SendMessage_Stream_PostsJsonAndPassesEventsInOrder', async () => {
    const api = stubFetch({
      [SEND]: () =>
        streamResponse([
          sseEvent({ type: 'textDelta', text: 'I added ' }),
          sseEvent({ type: 'toolCalled', tool: 'create_task', status: 'succeeded' }),
          sseEvent({ type: 'dataChanged', resources: ['tasks', 'lists'] }),
          sseEvent({ type: 'ping' }),
          sseEvent({ type: 'textDelta', text: 'the task.' }),
          sseEvent({ type: 'done', turnId: 't1' }),
        ]),
    });

    const { events, result } = send();

    await expect(result).resolves.toBe('done');
    expect(api.callsTo(SEND).map((r) => r.body)).toEqual([request]);
    const init = api.fetchMock.mock.calls[0]?.[1];
    expect(new Headers(init?.headers).get('Content-Type')).toBe('application/json');
    expect(new Headers(init?.headers).get('Accept')).toBe('text/event-stream');
    expect(init?.credentials).toBe('same-origin');
    expect(events.map((e) => e.type)).toEqual([
      'textDelta',
      'toolCalled',
      'dataChanged',
      'textDelta',
      'done',
    ]);
  });

  it('SendMessage_ChunksSplitMidLineAndMidCharacter_ParsesEvents', async () => {
    const bytes = new TextEncoder().encode(
      sseEvent({ type: 'textDelta', text: 'Grüße 👋' }) + sseEvent({ type: 'done', turnId: 't' }),
    );
    // One byte per chunk: lines, JSON and multi-byte characters are all split.
    const pieces = Array.from(bytes, (b) => new Uint8Array([b]));
    stubFetch({ [SEND]: () => streamResponse(pieces) });

    const { events, result } = send();

    await expect(result).resolves.toBe('done');
    expect(events).toEqual([
      { type: 'textDelta', text: 'Grüße 👋' },
      { type: 'done', turnId: 't' },
    ]);
  });

  it('SendMessage_ErrorEvent_ResolvesErrorAndStopsReading', async () => {
    const stream = liveStream();
    stubFetch({ [SEND]: () => stream.response });

    const { events, result } = send();
    stream.send({ type: 'error', title: 'The assistant is busy', detail: 'Please try again.' });

    await expect(result).resolves.toBe('error');
    expect(events).toEqual([
      { type: 'error', title: 'The assistant is busy', detail: 'Please try again.' },
    ]);
    expect(stream.isCancelled()).toBe(true);
  });

  it.each([
    ['ends', (s: ReturnType<typeof liveStream>) => s.close()],
    ['breaks', (s: ReturnType<typeof liveStream>) => s.fail()],
  ])('SendMessage_Body%sWithoutDoneOrError_ResolvesLost', async (_name, cut) => {
    const stream = liveStream();
    stubFetch({ [SEND]: () => stream.response });

    const { events, result } = send();
    stream.send({ type: 'textDelta', text: 'Half' });
    await vi.waitFor(() => expect(events).toHaveLength(1));
    stream.sendText('data: {"type":"done"');
    cut(stream);

    await expect(result).resolves.toBe('lost');
    expect(events).toEqual([{ type: 'textDelta', text: 'Half' }]);
  });

  it('SendMessage_Stop_RejectsWithAbortAndCancelsTheReader', async () => {
    const stream = liveStream();
    stubFetch({ [SEND]: () => stream.response });
    const controller = new AbortController();

    const { events, result } = send({ signal: controller.signal });
    stream.send({ type: 'textDelta', text: 'Part' });
    await vi.waitFor(() => expect(events).toHaveLength(1));
    controller.abort();

    const error: unknown = await result.catch((e: unknown) => e);
    expect(isAbortError(error)).toBe(true);
    expect(stream.isCancelled()).toBe(true);
  });

  it.each([
    [
      '409 already sent',
      problem(409, { detail: 'This message was already sent.' }),
      { status: 409, detail: 'This message was already sent.' },
    ],
    [
      '429 user limit',
      problem(429, { detail: 'Limit.', code: 'userLimit', resetsAt: '2027-01-01T00:00:00Z' }),
      { status: 429, code: 'userLimit', resetsAt: '2027-01-01T00:00:00Z' },
    ],
    ['403', problem(403, { detail: 'Not available.' }), { status: 403 }],
  ])('SendMessage_%s_RejectsWithApiError', async (_name, response, expected) => {
    stubFetch({ [SEND]: () => response });

    const error: unknown = await send().result.catch((e: unknown) => e);

    expect(error).toBeInstanceOf(ApiError);
    expect(error).toMatchObject(expected);
    expect(isOnline()).toBe(true);
  });

  it('SendMessage_NoResponse_RejectsWithNetworkErrorAndGoesOffline', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(() => Promise.reject(new TypeError('Failed to fetch'))),
    );

    const error: unknown = await send().result.catch((e: unknown) => e);

    expect(error).toBeInstanceOf(NetworkError);
    expect(isOnline()).toBe(false);
  });

  it('SendMessage_NoResponseWithinTimeLimit_RejectsWithTimeout', async () => {
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });
    vi.stubGlobal(
      'fetch',
      vi.fn(
        (_input: unknown, init?: RequestInit) =>
          new Promise<Response>((_resolve, reject) => {
            init?.signal?.addEventListener('abort', () =>
              reject(new DOMException('aborted', 'AbortError')),
            );
          }),
      ),
    );

    const result = send().result.catch((e: unknown) => e);
    await vi.advanceTimersByTimeAsync(API_TIMEOUT_MS);
    const error: unknown = await result;

    expect(error).toBeInstanceOf(NetworkError);
    expect(error).toMatchObject({ kind: 'timeout' });
  });

  it('SendMessage_HeadersArrived_NoTimeLimitAfterwards', async () => {
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });
    const stream = liveStream();
    stubFetch({ [SEND]: () => stream.response });

    // The `200` came, but no event yet (SPEC 11.13: the headers are bytes too).
    const { events, result } = send();
    await vi.advanceTimersByTimeAsync(API_TIMEOUT_MS * 2);
    stream.send({ type: 'done', turnId: 't' });

    await expect(result).resolves.toBe('done');
    expect(events).toEqual([{ type: 'done', turnId: 't' }]);
    expect(stream.isCancelled()).toBe(true);
  });

  it('SendMessage_OkButNotAnEventStream_RejectsWithUnexpectedResponse', async () => {
    stubFetch({ [SEND]: () => json({ hello: 1 }) });

    await expect(send().result).rejects.toBeInstanceOf(UnexpectedResponseError);
  });
});
