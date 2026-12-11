import { useMutation, useQuery, useQueryClient, type QueryClient } from '@tanstack/react-query';
import { useCallback, useEffect, useRef, useState } from 'react';
import { ApiError } from '../../shared/api/errors';
import { queryKeys } from '../../shared/api/queryKeys';
import { useTimeZone } from '../../shared/hooks/useTimeZone';
import { invalidateTaskData } from '../tasks/hooks';
import {
  clearConversation,
  getAssistantStatus,
  getConversation,
  isAbortError,
  sendMessage,
  type SendMessageOptions,
} from './api';
import {
  ALREADY_SENT_DETAIL,
  CONNECTION_LOST_MESSAGE,
  sendErrorNotice,
  type ChatNotice,
} from './messages';
import type {
  AssistantEvent,
  ConfirmationRequiredEvent,
  ConversationDto,
  SendMessageRequest,
  StreamEnd,
  ToolCalledEvent,
} from './types';

/** While the last stored turn is `running` (another tab, a lost connection), the conversation refetches (SPEC 11.14). */
export const RUNNING_POLL_MS = 3_000;

/** `GET /assistant/status` (`['assistant','status']`): shows or hides the assistant (SPEC 11.14). */
export function useAssistantStatus() {
  return useQuery({
    queryKey: queryKeys.assistant.status,
    queryFn: ({ signal }) => getAssistantStatus(signal),
  });
}

export function lastTurnRunning(data: ConversationDto | undefined): boolean {
  return data?.turns.at(-1)?.status === 'running';
}

/**
 * `GET /assistant/conversation` (`['assistant','conversation']`). Refetches every 3 s while its last turn is
 * `running`, unless `poll` is `false` (this tab is streaming that turn itself).
 */
export function useConversation({ enabled = true, poll = true } = {}) {
  return useQuery({
    queryKey: queryKeys.assistant.conversation,
    queryFn: ({ signal }) => getConversation(signal),
    enabled,
    refetchInterval: (query) =>
      poll && lastTurnRunning(query.state.data) ? RUNNING_POLL_MS : false,
  });
}

/**
 * After every end of a turn (also Stop and errors) tasks, lists, the conversation and the status are
 * refetched, because an event can be lost (SPEC 11.14). `conversation` settles when the conversation's
 * refetch has arrived, `all` when every refetch has.
 */
export function refreshAfterTurn(queryClient: QueryClient) {
  const conversation = queryClient.invalidateQueries({
    queryKey: queryKeys.assistant.conversation,
  });
  const all = Promise.all([
    invalidateTaskData(queryClient),
    queryClient.invalidateQueries({ queryKey: queryKeys.assistant.status }),
    conversation,
  ]);
  return { conversation, all };
}

/** `DELETE /assistant/conversation`; the conversation is refetched when it settles. */
export function useClearConversation() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: clearConversation,
    onSettled: () => queryClient.invalidateQueries({ queryKey: queryKeys.assistant.conversation }),
  });
}

/** The turn this tab is sending, shown until the stored conversation has it. */
export interface LiveTurn {
  clientMessageId: string;
  userText: string;
  /** The answer so far (plain text). */
  text: string;
  actions: ToolCalledEvent[];
  confirmation: ConfirmationRequiredEvent | null;
  /** The API accepted the message (`200`): the turn is stored. */
  accepted: boolean;
  /** The stream is still open. */
  answering: boolean;
  /**
   * The stream ended with `done` or `error`: the stored turn is finished, even while a copy of the
   * conversation that is still being refetched says `running`.
   */
  finished: boolean;
  /**
   * The refetch after the end (SPEC 11.14) has arrived. Until then, after a lost connection, the cached
   * conversation may not have this turn yet, or only an old `running` copy of it.
   */
  refreshed: boolean;
}

interface SendVariables extends Pick<SendMessageOptions, 'onEvent' | 'onOpen'> {
  request: SendMessageRequest;
  signal: AbortSignal;
}

/**
 * The chat (SPEC 11.5, 11.14): the typed draft, sending one message with its streamed answer, Stop, and
 * what to show and announce.
 *
 * - A new `clientMessageId` per message. Until the API accepts it, the same text is sent again with the same
 *   id (SPEC 11.7): after no response or Stop the API may have stored it, and a later failure (e.g. `429`)
 *   doesn't change that; a known id never runs twice. Nothing is resent automatically.
 * - The draft is cleared when the API accepts the message, or on `409` "already sent" (the message is in
 *   the conversation). On any other failure (`409` "still answering", `429`, `403`, no connection) it is kept.
 * - `dataChanged` invalidates `['tasks']` and `['lists']` at once; every end (done, error, lost, Stop, a
 *   failed request) refetches tasks, lists, the conversation and the status.
 * - `answering` ends with the stream; the refetch after it runs in the background (on a slow network it can
 *   take up to the API time limit). The page shows the live turn until the stored one has arrived.
 * - `announcement` is the whole answer once it is finished (for a polite live region; the streamed text
 *   itself is not one). Errors are in `notice`.
 * - The mutation is reset when it settles, so the message doesn't stay in the mutation cache. Leaving the
 *   page aborts the request (the turn ends as `Interrupted`).
 */
export function useAssistantChat() {
  const queryClient = useQueryClient();
  const timeZone = useTimeZone();
  const [draft, setDraft] = useState('');
  const [live, setLive] = useState<LiveTurn | null>(null);
  const [notice, setNotice] = useState<ChatNotice | null>(null);
  const [announcement, setAnnouncement] = useState('');
  const controllerRef = useRef<AbortController | null>(null);
  const retryRef = useRef<{ text: string; clientMessageId: string } | null>(null);

  const { mutateAsync, reset } = useMutation({
    // With `reset()` on settle: removed from the mutation cache at once, with the message in its variables.
    gcTime: 0,
    mutationFn: ({ request, signal, onEvent, onOpen }: SendVariables) =>
      sendMessage(request, { signal, onEvent, onOpen }),
  });

  useEffect(() => () => controllerRef.current?.abort(), []);

  const send = useCallback(async () => {
    const text = draft.trim();
    if (!text || controllerRef.current) return;

    const retry = retryRef.current;
    const clientMessageId =
      retry && retry.text === text ? retry.clientMessageId : crypto.randomUUID();
    retryRef.current = null;
    const controller = new AbortController();
    controllerRef.current = controller;
    setNotice(null);
    setAnnouncement('');
    setLive({
      clientMessageId,
      userText: text,
      text: '',
      actions: [],
      confirmation: null,
      accepted: false,
      answering: true,
      finished: false,
      refreshed: false,
    });

    let answer = '';
    let summary: string | null = null;
    let accepted = false;
    let end: StreamEnd | undefined;
    const update = (change: (turn: LiveTurn) => LiveTurn) =>
      setLive((turn) => (turn?.clientMessageId === clientMessageId ? change(turn) : turn));

    const onEvent = (event: AssistantEvent) => {
      switch (event.type) {
        case 'textDelta':
          answer += event.text;
          update((turn) => ({ ...turn, text: turn.text + event.text }));
          break;
        case 'toolCalled':
          update((turn) => ({ ...turn, actions: [...turn.actions, event] }));
          break;
        case 'dataChanged':
          void invalidateTaskData(queryClient);
          break;
        case 'confirmationRequired':
          summary = event.summary;
          update((turn) => ({ ...turn, confirmation: event }));
          break;
        case 'error':
          setNotice({ title: event.title, detail: event.detail });
          break;
        case 'done':
          break;
      }
    };

    try {
      end = await mutateAsync({
        request: { clientMessageId, message: text, timeZone },
        signal: controller.signal,
        onEvent,
        onOpen: () => {
          accepted = true;
          setDraft('');
          update((turn) => ({ ...turn, accepted: true }));
        },
      });
      if (end === 'done') {
        setAnnouncement([answer.trim(), summary].filter(Boolean).join(' '));
      } else if (end === 'lost') {
        setNotice({ detail: CONNECTION_LOST_MESSAGE });
      }
    } catch (error) {
      if (!accepted) {
        // The text is still in the field, so the live turn goes (it would show the message twice).
        setLive((turn) => (turn?.clientMessageId === clientMessageId ? null : turn));
        const alreadySent =
          error instanceof ApiError && error.status === 409 && error.detail === ALREADY_SENT_DETAIL;
        // "Already sent": the message is in the conversation, the field is cleared. Otherwise the same text
        // keeps this id, whatever the failure was.
        if (alreadySent) setDraft('');
        else retryRef.current = { text, clientMessageId };
      }
      // Stop is not an error. 401: the global handler ends the session and goes to sign-in.
      const unauthorized = error instanceof ApiError && error.status === 401;
      if (!isAbortError(error) && !unauthorized) setNotice(sendErrorNotice(error));
    } finally {
      reset();
      if (controllerRef.current === controller) controllerRef.current = null;
      const finished = end === 'done' || end === 'error';
      update((turn) => ({ ...turn, answering: false, finished }));
      const refresh = refreshAfterTurn(queryClient);
      await refresh.conversation;
      update((turn) => ({ ...turn, refreshed: true }));
      await refresh.all;
    }
  }, [draft, mutateAsync, queryClient, reset, timeZone]);

  const stop = useCallback(() => controllerRef.current?.abort(), []);

  /** Forgets the live turn and the last notice (after clearing the conversation). */
  const forget = useCallback(() => {
    setLive(null);
    setNotice(null);
    setAnnouncement('');
  }, []);

  return {
    draft,
    setDraft,
    live,
    /** The stream of this tab is open (Send becomes Stop). */
    isAnswering: live?.answering ?? false,
    notice,
    announcement,
    send,
    stop,
    forget,
  };
}
