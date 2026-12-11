import { QueryClientProvider, type QueryClient } from '@tanstack/react-query';
import { act, renderHook, waitFor } from '@testing-library/react';
import type { ReactNode } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { queryKeys } from '../../shared/api/queryKeys';
import { liveStream, sseEvent, streamResponse, turn } from '../../test/assistantApi';
import { json, problem, stubFetch, type StubRoutes } from '../../test/fetchStub';
import { createTestQueryClient } from '../../test/renderWithProviders';
import { RUNNING_POLL_MS, useAssistantChat, useConversation } from './hooks';
import { CONNECTION_LOST_MESSAGE } from './messages';
import type { SendMessageRequest } from './types';

const SEND = 'POST /assistant/messages';
const CONVERSATION = 'GET /assistant/conversation';
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

/** Every key the end of a turn refetches, seeded so their invalidation can be seen. */
const seededKeys = [
  queryKeys.tasks.completed,
  queryKeys.lists.all,
  queryKeys.assistant.conversation,
  queryKeys.assistant.status,
];

function seed(queryClient: QueryClient) {
  for (const key of seededKeys) queryClient.setQueryData(key, { seeded: true });
}

function invalidated(queryClient: QueryClient, key: readonly unknown[]): boolean {
  return queryClient.getQueryState(key)?.isInvalidated ?? false;
}

function renderChat(routes: StubRoutes) {
  const api = stubFetch(routes);
  const queryClient = createTestQueryClient();
  seed(queryClient);
  const wrapper = ({ children }: { children: ReactNode }) => (
    <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>
  );
  const hook = renderHook(() => useAssistantChat(), { wrapper });
  return { api, queryClient, ...hook };
}

type ChatResult = { current: ReturnType<typeof useAssistantChat> };

/** Types `text` and presses Send; returns the send, which resolves when the turn has ended. */
function startSend(result: ChatResult, text: string): Promise<void> {
  act(() => result.current.setDraft(text));
  let sending!: Promise<void>;
  act(() => {
    sending = result.current.send();
  });
  return sending;
}

/** `startSend` and wait for the end. */
function typeAndSend(result: ChatResult, text: string): Promise<void> {
  const sending = startSend(result, text);
  return act(() => sending);
}

function sentBodies(api: ReturnType<typeof stubFetch>): SendMessageRequest[] {
  return api.callsTo(SEND).map((r) => r.body as SendMessageRequest);
}

/** Answers sends in order, one each. */
function nextAnswer(answers: (() => Response)[]): Response {
  const answer = answers.shift();
  if (!answer) throw new Error('No answer left for this send.');
  return answer();
}

afterEach(() => {
  vi.useRealTimers();
});

describe('useAssistantChat', () => {
  it('Send_Stream_ShowsTextAsItArrivesClearsDraftAndAnnouncesWholeAnswerOnce', async () => {
    const stream = liveStream();
    const { api, queryClient, result } = renderChat({ [SEND]: () => stream.response });

    const sending = startSend(result, '  Add buy milk  ');
    await waitFor(() => expect(result.current.live?.accepted).toBe(true));
    expect(result.current.draft).toBe('');
    expect(result.current.isAnswering).toBe(true);

    stream.send({ type: 'textDelta', text: 'I added ' });
    await waitFor(() => expect(result.current.live?.text).toBe('I added '));
    expect(result.current.announcement).toBe('');
    stream.send({ type: 'toolCalled', tool: 'create_task', status: 'succeeded' });
    stream.send({ type: 'textDelta', text: 'the task.' });
    stream.send({ type: 'done', turnId: 't1' });
    await act(() => sending);

    expect(result.current.live).toMatchObject({
      userText: 'Add buy milk',
      text: 'I added the task.',
      actions: [{ tool: 'create_task', status: 'succeeded' }],
      answering: false,
    });
    expect(result.current.isAnswering).toBe(false);
    expect(result.current.announcement).toBe('I added the task.');
    expect(result.current.notice).toBeNull();

    const [body] = sentBodies(api);
    expect(body).toEqual({
      clientMessageId: expect.stringMatching(UUID) as unknown,
      message: 'Add buy milk',
      timeZone: 'America/Los_Angeles',
    });
    for (const key of seededKeys) expect(invalidated(queryClient, key)).toBe(true);
    // Reset when settled: the message text doesn't stay in the mutation cache.
    await waitFor(() => expect(queryClient.getMutationCache().getAll()).toHaveLength(0));
  });

  it('Send_DataChanged_InvalidatesTasksAndListsBeforeTheEnd', async () => {
    const stream = liveStream();
    const { queryClient, result } = renderChat({ [SEND]: () => stream.response });

    const sending = startSend(result, 'Add milk');
    stream.send({ type: 'dataChanged', resources: ['tasks', 'lists'] });

    await waitFor(() => expect(invalidated(queryClient, queryKeys.tasks.completed)).toBe(true));
    expect(invalidated(queryClient, queryKeys.lists.all)).toBe(true);
    expect(invalidated(queryClient, queryKeys.assistant.conversation)).toBe(false);

    stream.send({ type: 'done', turnId: 't1' });
    await act(() => sending);
  });

  it('Send_ConfirmationRequired_ShowsCardAndAnnouncesSummary', async () => {
    const summary = 'Delete "Buy milk" (Groceries)?';
    const { result } = renderChat({
      [SEND]: () =>
        streamResponse([
          sseEvent({ type: 'textDelta', text: 'Please confirm.' }),
          sseEvent({ type: 'confirmationRequired', action: 'deleteTask', taskId: 'x', summary }),
          sseEvent({ type: 'done', turnId: 't1' }),
        ]),
    });

    await typeAndSend(result, 'Delete buy milk');

    expect(result.current.live?.confirmation).toEqual({
      type: 'confirmationRequired',
      action: 'deleteTask',
      taskId: 'x',
      summary,
    });
    expect(result.current.announcement).toBe(`Please confirm. ${summary}`);
  });

  it('Send_ErrorEvent_ShowsTitleAndDetailWithoutAnnouncingTheAnswer', async () => {
    const { queryClient, result } = renderChat({
      [SEND]: () =>
        streamResponse([
          sseEvent({ type: 'textDelta', text: 'Partial' }),
          sseEvent({
            type: 'error',
            title: 'That took too long',
            detail: 'Anything already done stays done. Please try again.',
          }),
        ]),
    });

    await typeAndSend(result, 'Hello');

    expect(result.current.notice).toEqual({
      title: 'That took too long',
      detail: 'Anything already done stays done. Please try again.',
    });
    expect(result.current.announcement).toBe('');
    expect(result.current.live).toMatchObject({ text: 'Partial', answering: false });
    expect(invalidated(queryClient, queryKeys.assistant.conversation)).toBe(true);
  });

  it('Send_StreamEndsWithoutDoneOrError_ShowsConnectionLostAndRefetches', async () => {
    const { queryClient, result } = renderChat({
      [SEND]: () => streamResponse([sseEvent({ type: 'textDelta', text: 'Half' })]),
    });

    await typeAndSend(result, 'Hello');

    expect(result.current.notice).toEqual({ detail: CONNECTION_LOST_MESSAGE });
    // Lost: the server may still be answering.
    expect(result.current.live?.finished).toBe(false);
    expect(invalidated(queryClient, queryKeys.assistant.conversation)).toBe(true);
  });

  it('Send_409AlreadySent_ClearsDraftAndShowsDetail', async () => {
    const { queryClient, result } = renderChat({
      [SEND]: () => problem(409, { detail: 'This message was already sent.' }),
    });

    await typeAndSend(result, 'Hello');

    expect(result.current.draft).toBe('');
    expect(result.current.live).toBeNull();
    expect(result.current.notice).toEqual({ detail: 'This message was already sent.' });
    expect(invalidated(queryClient, queryKeys.assistant.conversation)).toBe(true);
  });

  it.each([
    ['409 still answering', problem(409, { detail: 'The assistant is still answering.' })],
    [
      '429 user limit',
      problem(429, {
        detail:
          'You have used your assistant allowance for this month. It resets on 1 January 2027 (UTC).',
        code: 'userLimit',
        resetsAt: '2027-01-01T00:00:00Z',
      }),
    ],
    ['429 rate limit', problem(429, { detail: 'Too many requests. Try again later.' })],
    ['403', problem(403, { detail: 'The assistant is not available for your account.' })],
  ])('Send_%s_KeepsDraftAndShowsDetail', async (_name, response) => {
    const detail = ((await response.clone().json()) as { detail: string }).detail;
    const { result } = renderChat({ [SEND]: () => response });

    await typeAndSend(result, 'Hello there');

    expect(result.current.draft).toBe('Hello there');
    expect(result.current.live).toBeNull();
    expect(result.current.notice).toEqual({ detail });
  });

  it('Send_AfterNoResponse_SameTextReusesIdOtherTextGetsNewId', async () => {
    let fail = true;
    const { api, result } = renderChat({
      [SEND]: () => {
        if (fail) throw new TypeError('Failed to fetch');
        return streamResponse([sseEvent({ type: 'done', turnId: 't' })]);
      },
    });

    await typeAndSend(result, 'Hello');
    expect(result.current.draft).toBe('Hello');
    expect(result.current.notice?.detail).toBe(
      "Couldn't reach the server. Check your connection and try again.",
    );
    fail = false;
    await typeAndSend(result, 'Hello');
    await typeAndSend(result, 'Hello');

    const ids = sentBodies(api).map((b) => b.clientMessageId);
    expect(ids).toHaveLength(3);
    expect(ids[1]).toBe(ids[0]);
    expect(ids[2]).not.toBe(ids[0]);
  });

  it('Send_NoResponseThen429_KeepsIdUntilAccepted', async () => {
    const answers: (() => Response)[] = [
      () => {
        throw new TypeError('Failed to fetch');
      },
      () => problem(429, { detail: 'Too many requests. Try again later.', code: 'rateLimit' }),
      () => problem(403, { detail: 'The assistant is not available for your account.' }),
      () => streamResponse([sseEvent({ type: 'done', turnId: 't' })]),
      () => streamResponse([sseEvent({ type: 'done', turnId: 'u' })]),
    ];
    const { api, result } = renderChat({ [SEND]: () => nextAnswer(answers) });

    for (let i = 0; i < 5; i++) await typeAndSend(result, 'Hello');

    const ids = sentBodies(api).map((b) => b.clientMessageId);
    // No response, 429 and 403: the API may have stored the first one, so the id stays until accepted.
    expect(new Set(ids.slice(0, 4)).size).toBe(1);
    // Accepted: the next message is a new one.
    expect(ids[4]).not.toBe(ids[0]);
  });

  it('Send_FailedThenOtherText_GetsNewId', async () => {
    let fail = true;
    const { api, result } = renderChat({
      [SEND]: () =>
        fail
          ? problem(429, { detail: 'Too many requests. Try again later.' })
          : streamResponse([sseEvent({ type: 'done', turnId: 't' })]),
    });

    await typeAndSend(result, 'Hello');
    fail = false;
    await typeAndSend(result, 'Hello there');

    const [first, second] = sentBodies(api).map((b) => b.clientMessageId);
    expect(second).not.toBe(first);
  });

  it('Send_AlreadySentAfterNoResponse_SameTextLaterIsANewMessage', async () => {
    const answers: (() => Response)[] = [
      () => {
        throw new TypeError('Failed to fetch');
      },
      () => problem(409, { detail: 'This message was already sent.' }),
      () => streamResponse([sseEvent({ type: 'done', turnId: 't' })]),
    ];
    const { api, result } = renderChat({ [SEND]: () => nextAnswer(answers) });

    await typeAndSend(result, 'Hello');
    await typeAndSend(result, 'Hello');
    expect(result.current.draft).toBe('');
    await typeAndSend(result, 'Hello');

    const ids = sentBodies(api).map((b) => b.clientMessageId);
    expect(ids[1]).toBe(ids[0]);
    expect(ids[2]).not.toBe(ids[0]);
  });

  it('Stop_BeforeAccepted_RemovesLiveTurnKeepsTextAndId', async () => {
    let release!: (response: Response) => void;
    const { api, result } = renderChat({
      [SEND]: () =>
        new Promise<Response>((resolve) => {
          release = resolve;
        }),
    });

    const sending = startSend(result, 'Hello');
    await waitFor(() => expect(api.callsTo(SEND)).toHaveLength(1));
    expect(result.current.live?.userText).toBe('Hello');
    act(() => result.current.stop());
    // The stubbed fetch ignores the abort signal: answer it after the abort, like a late response.
    release(streamResponse([sseEvent({ type: 'done', turnId: 't' })]));
    await act(() => sending);

    // Shown once: in the field, not also as a live turn.
    expect(result.current.live).toBeNull();
    expect(result.current.draft).toBe('Hello');
    expect(result.current.notice).toBeNull();

    api.routes[SEND] = () => streamResponse([sseEvent({ type: 'done', turnId: 't' })]);
    await typeAndSend(result, 'Hello');
    const [first, second] = sentBodies(api).map((b) => b.clientMessageId);
    expect(second).toBe(first);
  });

  it('Send_StreamEnded_AnsweringEndsBeforeTheRefetchFinishes', async () => {
    const api = stubFetch({
      [SEND]: () => streamResponse([sseEvent({ type: 'done', turnId: 't' })]),
      // The refetch after the turn hangs (a lossy network).
      [CONVERSATION]: () => new Promise<Response>(() => undefined),
    });
    const queryClient = createTestQueryClient();
    queryClient.setQueryData(queryKeys.assistant.conversation, { turns: [] });
    const wrapper = ({ children }: { children: ReactNode }) => (
      <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>
    );
    const { result } = renderHook(
      () => ({ chat: useAssistantChat(), conversation: useConversation() }),
      { wrapper },
    );
    const chat = {
      get current() {
        return result.current.chat;
      },
    };

    void startSend(chat, 'Hello');

    await waitFor(() => expect(api.callsTo(CONVERSATION).length).toBeGreaterThan(0));
    await waitFor(() => expect(result.current.chat.live?.answering).toBe(false));
    expect(result.current.chat.isAnswering).toBe(false);
    // Ended with `done`: the stored turn is finished, whatever a stale copy says.
    expect(result.current.chat.live?.finished).toBe(true);
  });

  it('Stop_WhileStreaming_AbortsKeepsPartialTextAndShowsNoError', async () => {
    const stream = liveStream();
    const { queryClient, result } = renderChat({ [SEND]: () => stream.response });

    const sending = startSend(result, 'Hello');
    stream.send({ type: 'textDelta', text: 'Partial' });
    await waitFor(() => expect(result.current.live?.text).toBe('Partial'));
    act(() => result.current.stop());
    await act(() => sending);

    expect(stream.isCancelled()).toBe(true);
    expect(result.current.isAnswering).toBe(false);
    expect(result.current.live?.text).toBe('Partial');
    expect(result.current.notice).toBeNull();
    expect(result.current.announcement).toBe('');
    expect(invalidated(queryClient, queryKeys.assistant.conversation)).toBe(true);
  });

  it('Unmount_WhileStreaming_AbortsTheRequest', async () => {
    const stream = liveStream();
    const { result, unmount } = renderChat({ [SEND]: () => stream.response });

    void startSend(result, 'Hello');
    await waitFor(() => expect(result.current.live?.accepted).toBe(true));
    unmount();

    await waitFor(() => expect(stream.isCancelled()).toBe(true));
  });

  it('Send_BlankDraft_SendsNothing', async () => {
    const { api, result } = renderChat({});
    await typeAndSend(result, '   ');
    expect(api.requests).toHaveLength(0);
  });
});

describe('useConversation', () => {
  it('UseConversation_LastTurnRunning_RefetchesEvery3sUntilItEnds', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    let turns = [turn({ status: 'running', assistantText: '' })];
    const api = stubFetch({ 'GET /assistant/conversation': () => json({ turns }) });
    const queryClient = createTestQueryClient();
    const wrapper = ({ children }: { children: ReactNode }) => (
      <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>
    );
    const { result } = renderHook(() => useConversation(), { wrapper });
    await waitFor(() => expect(result.current.data?.turns).toHaveLength(1));

    turns = [turn({ status: 'completed' })];
    await act(() => vi.advanceTimersByTimeAsync(RUNNING_POLL_MS));
    await waitFor(() => expect(result.current.data?.turns[0]?.status).toBe('completed'));
    await act(() => vi.advanceTimersByTimeAsync(RUNNING_POLL_MS * 2));

    expect(api.callsTo('GET /assistant/conversation')).toHaveLength(2);
  });

  it('UseConversation_PollOff_DoesNotRefetch', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    const api = stubFetch({
      'GET /assistant/conversation': () => json({ turns: [turn({ status: 'running' })] }),
    });
    const queryClient = createTestQueryClient();
    const wrapper = ({ children }: { children: ReactNode }) => (
      <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>
    );
    const { result } = renderHook(() => useConversation({ poll: false }), { wrapper });
    await waitFor(() => expect(result.current.isSuccess).toBe(true));

    await act(() => vi.advanceTimersByTimeAsync(RUNNING_POLL_MS * 2));

    expect(api.callsTo('GET /assistant/conversation')).toHaveLength(1);
  });
});
