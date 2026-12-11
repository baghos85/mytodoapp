import { act, screen, waitFor, within } from '@testing-library/react';
import { beforeAll, describe, expect, it, vi } from 'vitest';
import { queryKeys } from '../../shared/api/queryKeys';
import {
  availableStatus,
  liveStream,
  notAvailableStatus,
  sseEvent,
  streamResponse,
  turn,
} from '../../test/assistantApi';
import {
  json,
  meHandler,
  noContent,
  problem,
  stubFetch,
  type StubHandler,
} from '../../test/fetchStub';
import { createTestQueryClient, renderRoute } from '../../test/renderWithProviders';
import { setViewportWidth, viewports } from '../../test/viewport';
import type { AssistantStatusDto, AssistantTurnDto } from './types';

const SEND = 'POST /assistant/messages';
const CONVERSATION = 'GET /assistant/conversation';
const TASK_ID = '0193a1b2-0000-7000-8000-0000000000d1';
const SUMMARY = 'Delete "Buy milk" (Groceries, due 2026-12-12)?';

interface AssistantApiOptions {
  status?: AssistantStatusDto;
  turns?: AssistantTurnDto[];
  send?: StubHandler;
}

/** `me`, the assistant endpoints and the task delete; `turns` can be changed while the test runs. */
function stubAssistantApi({
  status = availableStatus,
  turns = [],
  send,
}: AssistantApiOptions = {}) {
  const state = { turns };
  const api = stubFetch({
    'GET /auth/me': meHandler(),
    'GET /assistant/status': () => json(status),
    [CONVERSATION]: () => json({ turns: state.turns }),
    'DELETE /assistant/conversation': () => {
      state.turns = [];
      return noContent();
    },
    [`DELETE /tasks/${TASK_ID}`]: () => noContent(),
    ...(send ? { [SEND]: send } : {}),
  });
  return { api, state };
}

async function renderAssistant() {
  const queryClient = createTestQueryClient();
  const result = renderRoute('/assistant', queryClient);
  await screen.findByRole('heading', { level: 1, name: 'Assistant' });
  return result;
}

/** The page, once its data is shown. */
async function renderChatPage() {
  const result = await renderAssistant();
  await main().findByRole('textbox', { name: 'Message' });
  return result;
}

const main = () => within(screen.getByRole('main'));
const field = () => main().getByRole('textbox', { name: 'Message' });
const conversation = () => within(main().getByRole('region', { name: 'Conversation' }));
const announcer = () => main().getByRole('status');

function goOffline() {
  vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false);
  window.dispatchEvent(new Event('offline'));
}

// The page is a lazy route module: load it up front (docs/LEARNINGS.md).
beforeAll(async () => {
  await import('./AssistantPage');
});

describe('AssistantPage', () => {
  it('AssistantPage_Available_ShowsTurnsActionsUsageDisclaimerAndNavItem', async () => {
    stubAssistantApi({
      turns: [
        turn({
          userText: 'Add buy milk',
          assistantText: 'I added "Buy milk".',
          actionsDone: ['create_task'],
        }),
        turn({ userText: 'And bread?', assistantText: 'Half', status: 'interrupted' }),
      ],
    });
    await renderChatPage();

    expect(conversation().getByText('Add buy milk')).toBeInTheDocument();
    expect(conversation().getByText('I added "Buy milk".')).toBeInTheDocument();
    expect(conversation().getByText('Added a task')).toBeInTheDocument();
    expect(conversation().getByText('This answer was not finished.')).toBeInTheDocument();
    expect(main().getByText("12% of this month's allowance used")).toBeInTheDocument();
    expect(field()).toHaveAccessibleDescription(
      'The assistant can make mistakes. Your messages and the tasks it looks up are sent to an AI provider. Privacy',
    );
    expect(main().getByRole('link', { name: 'Privacy' })).toHaveAttribute('href', '/privacy');
    const nav = screen.getByRole('navigation', { name: 'Main' });
    expect(within(nav).getByRole('link', { name: 'Assistant' })).toHaveAttribute(
      'aria-current',
      'page',
    );
  });

  it('AssistantPage_Mobile_BottomNavigationHasAssistant', async () => {
    setViewportWidth(viewports.mobile);
    stubAssistantApi();
    await renderChatPage();

    const nav = screen.getByRole('navigation', { name: 'Main' });
    expect(
      within(nav)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual(['Today', 'Upcoming', 'Completed', 'Lists', 'Assistant']);
  });

  it.each([
    ['desktop', viewports.desktop],
    ['mobile', viewports.mobile],
  ])('AssistantPage_NotAllowed_%s_HiddenFromNavAndPageSaysNotAvailable', async (_name, width) => {
    setViewportWidth(width);
    const { api } = stubAssistantApi({ status: notAvailableStatus });
    await renderAssistant();

    expect(
      await main().findByText('The assistant is not available for your account.'),
    ).toBeInTheDocument();
    expect(main().queryByRole('textbox')).not.toBeInTheDocument();
    const nav = screen.getByRole('navigation', { name: 'Main' });
    expect(within(nav).queryByRole('link', { name: 'Assistant' })).not.toBeInTheDocument();
    expect(api.callsTo(CONVERSATION)).toHaveLength(0);
  });

  it('Send_Enter_StreamsTextAnnouncesOnceAndKeepsFocusInField', async () => {
    const stream = liveStream();
    const { api, state } = stubAssistantApi({ send: () => stream.response });
    const { user } = await renderChatPage();

    await user.type(field(), 'Add buy milk{Enter}');
    await waitFor(() => expect(field()).toHaveValue(''));
    expect(field()).toHaveFocus();
    expect(main().getByRole('button', { name: 'Stop' })).toBeInTheDocument();

    stream.send({ type: 'textDelta', text: 'I added ' });
    expect(await conversation().findByText('I added')).toBeInTheDocument();
    // The streamed text is not announced while it is written.
    expect(announcer()).toHaveTextContent('');
    stream.send({ type: 'toolCalled', tool: 'create_task', status: 'succeeded' });
    stream.send({ type: 'textDelta', text: '"Buy milk".' });
    state.turns = [
      turn({
        clientMessageId: (api.callsTo(SEND)[0]?.body as { clientMessageId: string })
          .clientMessageId,
        userText: 'Add buy milk',
        assistantText: 'I added "Buy milk".',
        actionsDone: ['create_task'],
      }),
    ];
    stream.send({ type: 'done', turnId: 't1' });

    await waitFor(() => expect(announcer()).toHaveTextContent('I added "Buy milk".'));
    expect(conversation().getByText('I added "Buy milk".')).toBeInTheDocument();
    expect(conversation().getAllByText('Added a task')).toHaveLength(1);
    expect(conversation().getAllByText('Add buy milk')).toHaveLength(1);
    expect(main().getByRole('button', { name: 'Send' })).toBeInTheDocument();
    expect(api.callsTo(SEND).map((r) => r.body)).toEqual([
      expect.objectContaining({ message: 'Add buy milk', timeZone: 'America/Los_Angeles' }),
    ]);
  });

  it('Field_ShiftEnter_AddsNewLineWithoutSending', async () => {
    const { api } = stubAssistantApi();
    const { user } = await renderChatPage();

    await user.type(field(), 'Line 1{Shift>}{Enter}{/Shift}Line 2');

    expect(field()).toHaveValue('Line 1\nLine 2');
    expect(api.callsTo(SEND)).toHaveLength(0);
  });

  it('Answer_HtmlAndMarkdown_IsShownAsPlainText', async () => {
    const text = '<b>bold</b> **stars** [link](https://example.com) <img src=x>';
    stubAssistantApi({ turns: [turn({ assistantText: text })] });
    await renderChatPage();

    expect(conversation().getByText(text)).toBeInTheDocument();
    expect(main().queryByRole('link', { name: 'link' })).not.toBeInTheDocument();
    expect(main().queryByRole('img')).not.toBeInTheDocument();
    expect(document.querySelector('main b')).toBeNull();
  });

  it('Send_DataChanged_InvalidatesTasksAndLists', async () => {
    const stream = liveStream();
    stubAssistantApi({ send: () => stream.response });
    const { user, queryClient } = await renderChatPage();
    queryClient.setQueryData(queryKeys.tasks.completed, { items: [], truncated: false });
    queryClient.setQueryData(queryKeys.lists.detail('x'), { id: 'x' });

    await user.type(field(), 'Add milk{Enter}');
    stream.send({ type: 'dataChanged', resources: ['tasks', 'lists'] });

    await waitFor(() =>
      expect(queryClient.getQueryState(queryKeys.tasks.completed)?.isInvalidated).toBe(true),
    );
    expect(queryClient.getQueryState(queryKeys.lists.detail('x'))?.isInvalidated).toBe(true);
    stream.send({ type: 'done', turnId: 't' });
  });

  it('ConfirmCard_Delete_CallsTaskDeleteAndCloses', async () => {
    const { api, state } = stubAssistantApi({
      send: () =>
        streamResponse([
          sseEvent({ type: 'textDelta', text: 'Please confirm.' }),
          sseEvent({
            type: 'confirmationRequired',
            action: 'deleteTask',
            taskId: TASK_ID,
            summary: SUMMARY,
          }),
          sseEvent({ type: 'done', turnId: 't' }),
        ]),
    });
    const { user } = await renderChatPage();

    await user.type(field(), 'Delete buy milk{Enter}');
    const card = await main().findByRole('group', { name: SUMMARY });
    await waitFor(() => expect(announcer()).toHaveTextContent(`Please confirm. ${SUMMARY}`));
    const remove = within(card).getByRole('button', { name: /Buy milk/ });
    expect(remove).toHaveTextContent('Delete');
    expect(remove).toHaveAccessibleName('Delete "Buy milk" (Groceries, due 2026-12-12)');

    state.turns = [];
    const conversationCalls = api.callsTo(CONVERSATION).length;
    await user.click(remove);

    await waitFor(() =>
      expect(main().queryByRole('group', { name: SUMMARY })).not.toBeInTheDocument(),
    );
    expect(api.callsTo(`DELETE /tasks/${TASK_ID}`)).toHaveLength(1);
    await waitFor(() =>
      expect(api.callsTo(CONVERSATION).length).toBeGreaterThan(conversationCalls),
    );
    expect(field()).toHaveFocus();
  });

  it('ConfirmCard_DeleteGets404_KeepsTaskGoneMessageAfterRefetchAndFocusesField', async () => {
    const asked = turn({
      assistantText: 'Please confirm.',
      confirmation: { action: 'deleteTask', taskId: TASK_ID, summary: SUMMARY },
    });
    const { api, state } = stubAssistantApi({ turns: [asked] });
    api.routes[`DELETE /tasks/${TASK_ID}`] = () => {
      // Like the server (SPEC 11.4, 23): no confirmation for a task that no longer exists.
      state.turns = [{ ...asked, confirmation: null }];
      return problem(404, { detail: 'Task not found.' });
    };
    const { user } = await renderChatPage();
    const calls = api.callsTo(CONVERSATION).length;

    const card = main().getByRole('group', { name: SUMMARY });
    await user.click(within(card).getByRole('button', { name: /Buy milk/ }));

    expect(await main().findByRole('alert')).toHaveTextContent('This task no longer exists.');
    await waitFor(() => expect(api.callsTo(CONVERSATION).length).toBeGreaterThan(calls));
    await waitFor(() =>
      expect(main().queryByRole('group', { name: SUMMARY })).not.toBeInTheDocument(),
    );
    expect(main().getByRole('alert')).toHaveTextContent('This task no longer exists.');
    expect(field()).toHaveFocus();
  });

  it('ConfirmCard_Cancel_ClosesWithoutRequest', async () => {
    const { api } = stubAssistantApi({
      turns: [turn({ confirmation: { action: 'deleteTask', taskId: TASK_ID, summary: SUMMARY } })],
    });
    const { user } = await renderChatPage();

    const card = main().getByRole('group', { name: SUMMARY });
    await user.click(within(card).getByRole('button', { name: 'Cancel' }));

    expect(main().queryByRole('group', { name: SUMMARY })).not.toBeInTheDocument();
    expect(api.callsTo(`DELETE /tasks/${TASK_ID}`)).toHaveLength(0);
    expect(field()).toHaveFocus();
  });

  it('Send_409AlreadySent_ClearsFieldAndShowsConversation', async () => {
    const { api, state } = stubAssistantApi({
      send: () => {
        state.turns = [turn({ userText: 'Hello again', assistantText: 'Hi again' })];
        return problem(409, { detail: 'This message was already sent.' });
      },
    });
    const { user } = await renderChatPage();

    await user.type(field(), 'Hello again{Enter}');

    expect(await main().findByRole('alert')).toHaveTextContent('This message was already sent.');
    expect(field()).toHaveValue('');
    expect(await conversation().findByText('Hi again')).toBeInTheDocument();
    expect(api.callsTo(CONVERSATION).length).toBeGreaterThan(1);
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
    [
      '429 app limit',
      problem(429, {
        detail:
          "The assistant has reached this month's limit for all users. It resets on 1 January 2027 (UTC).",
        code: 'appLimit',
        resetsAt: '2027-01-01T00:00:00Z',
      }),
    ],
    ['429 rate limit', problem(429, { detail: 'Too many requests. Try again later.' })],
    ['403', problem(403, { detail: 'The assistant is not available for your account.' })],
  ])('Send_%s_KeepsTextAndShowsDetail', async (_name, response) => {
    const detail = ((await response.clone().json()) as { detail: string }).detail;
    stubAssistantApi({ send: () => response });
    const { user } = await renderChatPage();

    await user.type(field(), 'Hello{Enter}');

    expect(await main().findByRole('alert')).toHaveTextContent(detail);
    expect(field()).toHaveValue('Hello');
  });

  it('Send_ErrorEvent_ShowsTitleAndDetail', async () => {
    stubAssistantApi({
      send: () =>
        streamResponse([
          sseEvent({
            type: 'error',
            title: 'The assistant is busy',
            detail: 'Please try again in a minute.',
          }),
        ]),
    });
    const { user } = await renderChatPage();

    await user.type(field(), 'Hello{Enter}');

    const alert = await main().findByRole('alert');
    expect(alert).toHaveTextContent('The assistant is busy');
    expect(alert).toHaveTextContent('Please try again in a minute.');
  });

  it('Stop_WhileAnswering_AbortsAndShowsSendAgain', async () => {
    const stream = liveStream();
    stubAssistantApi({ send: () => stream.response });
    const { user } = await renderChatPage();

    await user.type(field(), 'Hello{Enter}');
    stream.send({ type: 'textDelta', text: 'Partial' });
    await conversation().findByText('Partial');
    await user.click(main().getByRole('button', { name: 'Stop' }));

    expect(await main().findByRole('button', { name: 'Send' })).toBeInTheDocument();
    expect(stream.isCancelled()).toBe(true);
    expect(main().queryByRole('alert')).not.toBeInTheDocument();
  });

  it('Send_ConnectionLost_ShowsStoredTextAndDisablesSendWhileRunning', async () => {
    const stream = liveStream();
    const { api, state } = stubAssistantApi({ send: () => stream.response });
    const { user, queryClient } = await renderChatPage();

    await user.type(field(), 'Hello{Enter}');
    stream.send({ type: 'textDelta', text: 'Partial' });
    await conversation().findByText('Partial');
    // The connection is cut; the server is still answering and has saved more of the text.
    const { clientMessageId } = api.callsTo(SEND)[0]?.body as { clientMessageId: string };
    const running = turn({ clientMessageId, userText: 'Hello', assistantText: 'Partial and more' });
    state.turns = [{ ...running, status: 'running' }];
    stream.close();

    expect(await main().findByRole('alert')).toHaveTextContent('The connection was lost.');
    expect(await conversation().findByText('Partial and more')).toBeInTheDocument();
    const send = main().getByRole('button', { name: 'Send' });
    expect(send).toBeDisabled();
    expect(send).toHaveAccessibleDescription('The assistant is still answering. Please wait.');

    // The next poll finds it finished.
    state.turns = [{ ...running, assistantText: 'Partial and more. Done.' }];
    await act(() => queryClient.invalidateQueries({ queryKey: queryKeys.assistant.conversation }));

    expect(await conversation().findByText('Partial and more. Done.')).toBeInTheDocument();
    expect(main().getByRole('button', { name: 'Send' })).toBeEnabled();
  });

  it('Send_ConnectionLostWhileRefetchIsSlow_KeepsLiveTextAndSendDisabledUntilItArrives', async () => {
    const stream = liveStream();
    const { api, state } = stubAssistantApi({ send: () => stream.response });
    const { user } = await renderChatPage();

    await user.type(field(), 'Hello{Enter}');
    stream.send({ type: 'textDelta', text: 'Partial' });
    await conversation().findByText('Partial');
    // The refetch after the end hangs (a slow network); the cache doesn't have this turn yet.
    let arrive: (() => void) | undefined;
    api.routes[CONVERSATION] = () =>
      new Promise<Response>((resolve) => {
        arrive = () => resolve(json({ turns: state.turns }));
      });
    stream.close();

    expect(await main().findByRole('alert')).toHaveTextContent('The connection was lost.');
    const send = main().getByRole('button', { name: 'Send' });
    expect(send).toBeDisabled();
    expect(send).toHaveAccessibleDescription('The assistant is still answering. Please wait.');
    expect(conversation().getByText('Partial')).toBeInTheDocument();

    // The refetch arrives: the server has finished the turn meanwhile.
    const { clientMessageId } = api.callsTo(SEND)[0]?.body as { clientMessageId: string };
    state.turns = [turn({ clientMessageId, userText: 'Hello', assistantText: 'Partial. Done.' })];
    await waitFor(() => expect(arrive).toBeDefined());
    act(() => arrive?.());

    expect(await conversation().findByText('Partial. Done.')).toBeInTheDocument();
    expect(main().getByRole('button', { name: 'Send' })).toBeEnabled();
  });

  it('Send_ConnectionLostWithStaleRunningCopy_KeepsLiveTextUntilRefetchArrives', async () => {
    const stream = liveStream();
    const { api, state } = stubAssistantApi({ send: () => stream.response });
    const { user, queryClient } = await renderChatPage();

    await user.type(field(), 'Hello{Enter}');
    stream.send({ type: 'textDelta', text: 'Partial' });
    await conversation().findByText('Partial');
    // A refetch during the stream (e.g. window focus) cached the turn as `running` without text.
    const { clientMessageId } = api.callsTo(SEND)[0]?.body as { clientMessageId: string };
    const running = turn({ clientMessageId, userText: 'Hello', status: 'running' });
    state.turns = [{ ...running, assistantText: '' }];
    await act(() => queryClient.refetchQueries({ queryKey: queryKeys.assistant.conversation }));
    // The refetch after the end never answers.
    api.routes[CONVERSATION] = () => new Promise<Response>(() => undefined);
    stream.close();

    expect(await main().findByRole('alert')).toHaveTextContent('The connection was lost.');
    expect(conversation().getByText('Partial')).toBeInTheDocument();
    expect(conversation().queryByText('Answering…')).not.toBeInTheDocument();
    expect(main().getByRole('button', { name: 'Send' })).toBeDisabled();
  });

  it('Send_DoneWhileRefetchIsSlow_StaleRunningCopyDoesNotHideAnswerOrBlockSend', async () => {
    const stream = liveStream();
    const { api, state } = stubAssistantApi({ send: () => stream.response });
    const { user, queryClient } = await renderChatPage();

    await user.type(field(), 'Hello{Enter}');
    stream.send({ type: 'textDelta', text: 'Partial' });
    await conversation().findByText('Partial');
    // A refetch during the stream (e.g. window focus) cached the turn as `running`.
    const { clientMessageId } = api.callsTo(SEND)[0]?.body as { clientMessageId: string };
    state.turns = [
      turn({ clientMessageId, userText: 'Hello', assistantText: '', status: 'running' }),
    ];
    await act(() => queryClient.refetchQueries({ queryKey: queryKeys.assistant.conversation }));
    // The refetch after the end hangs (a slow network).
    api.routes[CONVERSATION] = () => new Promise<Response>(() => undefined);
    stream.send({ type: 'textDelta', text: ' and the rest.' });
    stream.send({ type: 'done', turnId: 't' });

    const send = await main().findByRole('button', { name: 'Send' });
    expect(conversation().getByText('Partial and the rest.')).toBeInTheDocument();
    expect(conversation().queryByText('Answering…')).not.toBeInTheDocument();
    expect(send).toBeEnabled();
  });

  it('Stop_StoredTurnStillRunning_KeepsPartialTextAndSendEnabled', async () => {
    const stream = liveStream();
    const { api, state } = stubAssistantApi({ send: () => stream.response });
    const { user } = await renderChatPage();

    await user.type(field(), 'Hello{Enter}');
    stream.send({ type: 'textDelta', text: 'Partial' });
    await conversation().findByText('Partial');
    // The server saves the stopped turn a moment later: the refetch after Stop still sees it running.
    const { clientMessageId } = api.callsTo(SEND)[0]?.body as { clientMessageId: string };
    state.turns = [
      turn({ clientMessageId, userText: 'Hello', assistantText: '', status: 'running' }),
    ];
    const calls = api.callsTo(CONVERSATION).length;
    await user.click(main().getByRole('button', { name: 'Stop' }));

    await waitFor(() => expect(api.callsTo(CONVERSATION).length).toBeGreaterThan(calls));
    const send = await main().findByRole('button', { name: 'Send' });
    expect(conversation().getByText('Partial')).toBeInTheDocument();
    expect(conversation().queryByText('Answering…')).not.toBeInTheDocument();
    expect(send).toBeEnabled();
  });

  it('AssistantPage_Offline_DisablesFieldAndButtonsWithReason', async () => {
    stubAssistantApi({ turns: [turn()] });
    await renderChatPage();

    act(goOffline);

    const reason = "You're offline. You need a connection to use the assistant.";
    expect(field()).toBeDisabled();
    expect(field()).toHaveAccessibleDescription(
      expect.stringContaining(reason) as unknown as string,
    );
    const send = main().getByRole('button', { name: 'Send' });
    expect(send).toBeDisabled();
    expect(send).toHaveAccessibleDescription(reason);
    expect(main().getByRole('button', { name: 'Clear conversation' })).toBeDisabled();
  });

  it('AssistantPage_RefetchFailsOffline_KeepsChatWithFieldDisabled', async () => {
    const { api } = stubAssistantApi({ turns: [turn({ assistantText: 'Saved answer' })] });
    const { queryClient } = await renderChatPage();

    // A refetch without a response (e.g. on window focus) fails and switches the app to offline (SPEC 7.5).
    const noNetwork = () => Promise.reject(new TypeError('Failed to fetch'));
    api.routes[CONVERSATION] = noNetwork;
    api.routes['GET /assistant/status'] = noNetwork;
    await act(() => queryClient.refetchQueries({ queryKey: queryKeys.assistant.all }));

    expect(queryClient.getQueryState(queryKeys.assistant.conversation)?.status).toBe('error');
    expect(conversation().getByText('Saved answer')).toBeInTheDocument();
    expect(field()).toBeDisabled();
    expect(field()).toHaveAccessibleDescription(
      expect.stringContaining(
        "You're offline. You need a connection to use the assistant.",
      ) as unknown as string,
    );
    expect(main().queryByText("This page isn't available offline.")).not.toBeInTheDocument();
  });

  it('AssistantPage_FirstLoadFails_ShowsAlertWithRetry', async () => {
    const { api } = stubAssistantApi();
    api.routes['GET /assistant/status'] = () => problem(500);
    const { user } = await renderAssistant();

    const alert = await main().findByRole('alert');
    expect(alert).toHaveTextContent("Couldn't load the assistant.");
    api.routes['GET /assistant/status'] = () => json(availableStatus);
    await user.click(within(alert).getByRole('button', { name: 'Retry' }));

    expect(await main().findByRole('textbox', { name: 'Message' })).toBeInTheDocument();
  });

  it('AssistantPage_LastTurnRunningElsewhere_DisablesSend', async () => {
    stubAssistantApi({ turns: [turn({ status: 'running', assistantText: '' })] });
    await renderChatPage();

    const send = main().getByRole('button', { name: 'Send' });
    expect(send).toBeDisabled();
    expect(send).toHaveAccessibleDescription('The assistant is still answering. Please wait.');
  });

  it('AssistantPage_LimitReached_ShowsResetAndDisablesSend', async () => {
    stubAssistantApi({
      status: { ...availableStatus, usedPercent: 100, limitReached: 'user' },
    });
    await renderChatPage();

    const text =
      'You have used your assistant allowance for this month. It resets on 1 January 2027 (UTC).';
    expect(main().getAllByText(text).length).toBeGreaterThan(0);
    expect(main().getByRole('button', { name: 'Send' })).toBeDisabled();
  });

  it('Field_NearTheLimit_ShowsCounter', async () => {
    stubAssistantApi();
    const { user } = await renderChatPage();

    await user.click(field());
    await user.paste('x'.repeat(1850));

    expect(main().getByText('1850 of 2000 characters')).toBeInTheDocument();
    expect(field()).toHaveAttribute('maxLength', '2000');
  });

  it('ClearConversation_Confirmed_DeletesAndShowsEmptyConversation', async () => {
    const { api } = stubAssistantApi({ turns: [turn({ assistantText: 'Old answer' })] });
    const { user } = await renderChatPage();

    await user.click(main().getByRole('button', { name: 'Clear conversation' }));
    const dialog = screen.getByRole('dialog', { name: 'Clear the conversation?' });
    await user.click(within(dialog).getByRole('button', { name: 'Clear' }));

    expect(
      await main().findByText(
        'Ask me in your own words to see, add, change or complete your tasks.',
      ),
    ).toBeInTheDocument();
    expect(api.callsTo('DELETE /assistant/conversation')).toHaveLength(1);
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    // The opener is disabled now (nothing to clear): focus goes to the field, not to `body`.
    await waitFor(() => expect(field()).toHaveFocus());
  });

  it('ClearConversation_409_ShowsDetailInDialog', async () => {
    const { api } = stubAssistantApi({ turns: [turn()] });
    api.routes['DELETE /assistant/conversation'] = () =>
      problem(409, { detail: 'The assistant is still answering.' });
    const { user } = await renderChatPage();

    await user.click(main().getByRole('button', { name: 'Clear conversation' }));
    const dialog = screen.getByRole('dialog', { name: 'Clear the conversation?' });
    await user.click(within(dialog).getByRole('button', { name: 'Clear' }));

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(
      'The assistant is still answering.',
    );
  });
});
