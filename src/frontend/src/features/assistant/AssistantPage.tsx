import { useEffect, useId, useRef, useState, type FormEvent, type KeyboardEvent } from 'react';
import { Link } from 'react-router';
import { ApiError, NetworkError } from '../../shared/api/errors';
import { useOnlineStatus } from '../../shared/hooks/useOnlineStatus';
import { Button } from '../../shared/ui/Button';
import { Dialog } from '../../shared/ui/Dialog';
import formStyles from '../../shared/ui/Form.module.css';
import { TextAreaField } from '../../shared/ui/TextAreaField';
import { OFFLINE_UNAVAILABLE_MESSAGE } from '../tasks/TaskList';
import styles from './AssistantPage.module.css';
import { ConfirmCard } from './ConfirmCard';
import {
  lastTurnRunning,
  useAssistantChat,
  useAssistantStatus,
  useClearConversation,
  useConversation,
  type LiveTurn,
} from './hooks';
import {
  actionLine,
  DISCLAIMER,
  limitMessage,
  NOT_AVAILABLE_MESSAGE,
  NOT_FINISHED_MESSAGE,
  OFFLINE_MESSAGE,
  STILL_ANSWERING_MESSAGE,
  TASK_GONE_MESSAGE,
  usedPercentLabel,
} from './messages';
import { MESSAGE_MAX_LENGTH, type AssistantTurnDto, type ConfirmationDto } from './types';

/** The counter appears from here on (SPEC 11.14: "counter near the limit"). */
const COUNTER_FROM = MESSAGE_MAX_LENGTH - 200;

interface ShownTurn {
  key: string;
  userText: string;
  text: string;
  actions: string[];
  unfinished: boolean;
  answering: boolean;
}

function fromStored(turn: AssistantTurnDto): ShownTurn {
  return {
    key: turn.clientMessageId,
    userText: turn.userText,
    text: turn.assistantText,
    actions: turn.actionsDone.flatMap((tool) => actionLine(tool, true) ?? []),
    unfinished: turn.status === 'failed' || turn.status === 'interrupted',
    answering: turn.status === 'running',
  };
}

function fromLive(turn: LiveTurn): ShownTurn {
  return {
    key: turn.clientMessageId,
    userText: turn.userText,
    text: turn.text,
    actions: turn.actions.flatMap((a) => actionLine(a.tool, a.status === 'succeeded') ?? []),
    unfinished: false,
    answering: turn.answering,
  };
}

function Turn({ turn }: { turn: ShownTurn }) {
  return (
    <li className={styles.turn}>
      <div className={styles.user}>
        <span className="visually-hidden">You: </span>
        <p className={styles.text}>{turn.userText}</p>
      </div>
      {(turn.text || turn.actions.length > 0 || turn.unfinished || turn.answering) && (
        <div className={styles.assistant}>
          <span className="visually-hidden">Assistant: </span>
          {/* Plain text only (SPEC 11.12): React escapes it; no Markdown, links or HTML. */}
          {turn.text && <p className={styles.text}>{turn.text}</p>}
          {!turn.text && turn.answering && <p className={styles.muted}>Answering…</p>}
          {turn.actions.length > 0 && (
            <ul className={styles.actions}>
              {/* Index keys: the lines of a turn only ever grow at the end, they are never reordered. */}
              {turn.actions.map((line, i) => (
                <li key={i}>{line}</li>
              ))}
            </ul>
          )}
          {turn.unfinished && <p className={styles.muted}>{NOT_FINISHED_MESSAGE}</p>}
        </div>
      )}
    </li>
  );
}

/**
 * The AI assistant's chat (SPEC 11.14): stored turns oldest first, the answer streaming in, action lines,
 * the delete card, Send / Stop, Clear conversation and the monthly allowance. Hidden from navigation and
 * replaced by "The assistant is not available for your account." without access (AI6). Offline the field
 * and buttons are disabled with the reason; nothing of the chat is stored on the device beyond the query
 * cache of this session.
 */
export function AssistantPage() {
  const online = useOnlineStatus();
  const status = useAssistantStatus();
  const available = status.data?.available ?? false;
  const chat = useAssistantChat();
  const conversation = useConversation({ enabled: available, poll: !chat.isAnswering });
  const clear = useClearConversation();
  const [clearOpen, setClearOpen] = useState(false);
  const [dismissedCards, setDismissedCards] = useState<ReadonlySet<string>>(new Set());
  /** "This task no longer exists." after a card's Delete got `404`; the card itself is gone by then. */
  const [cardNotice, setCardNotice] = useState<string | null>(null);
  /** The `clientMessageId` of the turn this tab stopped (Stop), if any. */
  const [stoppedId, setStoppedId] = useState<string | null>(null);
  const focusFieldAfterClear = useRef(false);
  const fieldRef = useRef<HTMLTextAreaElement>(null);
  const reasonId = useId();
  const counterId = useId();
  const disclaimerId = useId();

  // After a successful Clear the dialog's opener ("Clear conversation") is disabled (nothing to clear), so
  // the dialog can't return focus to it: the field gets it. Runs after the dialog's own effect closed it.
  useEffect(() => {
    if (clearOpen || !focusFieldAfterClear.current) return;
    focusFieldAfterClear.current = false;
    fieldRef.current?.focus();
  }, [clearOpen]);

  // Error and offline states only when there is nothing to show: a failed background refetch (window
  // focus, a poll, the refetch after a lost stream) keeps the chat (SPEC 11.14), like `TaskQueryState`.
  const failed = !status.data ? status : available && !conversation.data ? conversation : null;
  if (failed?.isError) {
    const offline = !online && failed.error instanceof NetworkError;
    return (
      <div className={styles.page}>
        <h1>Assistant</h1>
        {offline ? (
          <p className={styles.notice}>{OFFLINE_UNAVAILABLE_MESSAGE}</p>
        ) : (
          <div role="alert" className={styles.notice}>
            <p>Couldn&apos;t load the assistant.</p>
            <Button
              variant="secondary"
              loading={status.isFetching || conversation.isFetching}
              onClick={() => {
                void status.refetch();
                if (available) void conversation.refetch();
              }}
            >
              Retry
            </Button>
          </div>
        )}
      </div>
    );
  }

  if (!status.data || (available && !conversation.data)) {
    return (
      <div className={styles.page}>
        <h1>Assistant</h1>
        <p className={styles.muted} role="status">
          Loading…
        </p>
      </div>
    );
  }

  if (!available) {
    return (
      <div className={styles.page}>
        <h1>Assistant</h1>
        <p className={styles.notice}>{NOT_AVAILABLE_MESSAGE}</p>
      </div>
    );
  }

  const { usedPercent, limitReached, resetsAt } = status.data;
  const stored = conversation.data?.turns ?? [];
  const live = chat.live;
  const liveStoredTurn = live
    ? stored.find((t) => t.clientMessageId === live.clientMessageId)
    : undefined;
  // A stored `running` copy of this tab's turn is out of date when the stream ended with `done` or `error`
  // (the refetch after it may still be on its way), or when this tab stopped it (the server saves it a
  // moment later). After a lost connection it is not: the server is still answering.
  const storedRunningIsStale =
    live !== null && (live.finished || stoppedId === live.clientMessageId);
  // After a lost connection the server is still answering, but until the refetch after the end has
  // arrived the cache may not have the turn yet, or only an older `running` copy (e.g. from a window-focus
  // refetch during the stream). Until then this tab's turn counts as running and its live text is shown.
  const lostAwaitingRefetch =
    live !== null &&
    live.accepted &&
    !live.answering &&
    !live.finished &&
    !live.refreshed &&
    stoppedId !== live.clientMessageId &&
    (liveStoredTurn === undefined || liveStoredTurn.status === 'running');
  // While this tab streams a turn, its live version wins; afterwards the stored one, once it is there.
  // A stored turn that is still `running` replaces the live one only after a lost connection, once the
  // refetch after the end has arrived; then the polls bring its newer text.
  const showLive =
    live !== null &&
    (live.answering ||
      lostAwaitingRefetch ||
      liveStoredTurn === undefined ||
      (liveStoredTurn.status === 'running' && storedRunningIsStale));
  const turns = [
    ...stored
      .filter((t) => !(showLive && t.clientMessageId === live.clientMessageId))
      .map(fromStored),
    ...(showLive ? [fromLive(live)] : []),
  ];
  // While the last turn is `running` (another tab, a lost connection), sending is disabled (SPEC 11.14);
  // not for this tab's own turn when its stored copy is out of date (see above).
  const otherRunning =
    !chat.isAnswering &&
    (lostAwaitingRefetch ||
      (lastTurnRunning(conversation.data) &&
        !(storedRunningIsStale && stored.at(-1)?.clientMessageId === live?.clientMessageId)));

  // Only the last turn's card is live (SPEC 11.6): the streamed one, else the stored one.
  const lastStored = stored.at(-1);
  const card: (ConfirmationDto & { key: string }) | null = showLive
    ? live.confirmation && {
        ...live.confirmation,
        key: `${live.clientMessageId}:${live.confirmation.taskId}`,
      }
    : lastStored?.confirmation
      ? {
          ...lastStored.confirmation,
          key: `${lastStored.clientMessageId}:${lastStored.confirmation.taskId}`,
        }
      : null;
  const showCard = card !== null && !dismissedCards.has(card.key);

  const blockedReason = !online
    ? OFFLINE_MESSAGE
    : limitReached
      ? limitMessage(limitReached, resetsAt)
      : otherRunning
        ? `${STILL_ANSWERING_MESSAGE} Please wait.`
        : null;
  const canSend = blockedReason === null && !chat.isAnswering;
  const length = chat.draft.trim().length;

  const focusField = () => fieldRef.current?.focus();

  const onSubmit = (event: FormEvent) => {
    event.preventDefault();
    if (!canSend || length === 0) return;
    setCardNotice(null);
    void chat.send();
    focusField();
  };

  const onKeyDown = (event: KeyboardEvent<HTMLTextAreaElement>) => {
    // Enter sends, Shift+Enter is a new line; not while an input method is composing.
    if (event.key !== 'Enter' || event.shiftKey || event.nativeEvent.isComposing) return;
    event.preventDefault();
    event.currentTarget.form?.requestSubmit();
  };

  const closeCard = () => {
    if (card) setDismissedCards((keys) => new Set(keys).add(card.key));
    focusField();
  };

  // The refetch after a `404` removes the card (the server sends no confirmation for a task that is gone,
  // SPEC 11.4), so the message is shown outside it and focus moves to the field.
  const onCardTaskGone = () => {
    setCardNotice(TASK_GONE_MESSAGE);
    closeCard();
  };

  const closeClear = () => {
    setClearOpen(false);
    clear.reset();
  };

  const onClear = () => {
    clear.mutate(undefined, {
      onSuccess: () => {
        chat.forget();
        setDismissedCards(new Set());
        setCardNotice(null);
        focusFieldAfterClear.current = true;
        setClearOpen(false);
        clear.reset();
      },
    });
  };

  const clearError =
    clear.error instanceof ApiError && clear.error.status === 409
      ? (clear.error.detail ?? STILL_ANSWERING_MESSAGE)
      : clear.isError
        ? "Couldn't clear the conversation. Please try again."
        : null;

  return (
    <div className={styles.page}>
      <div className={styles.header}>
        <h1>Assistant</h1>
        <Button
          variant="secondary"
          aria-haspopup="dialog"
          disabled={!online || chat.isAnswering || turns.length === 0}
          onClick={() => setClearOpen(true)}
        >
          Clear conversation
        </Button>
      </div>
      <p className={styles.muted}>
        {limitReached ? limitMessage(limitReached, resetsAt) : usedPercentLabel(usedPercent)}
      </p>

      <section aria-label="Conversation" className={styles.conversation}>
        {turns.length === 0 ? (
          <p className={styles.empty}>
            Ask me in your own words to see, add, change or complete your tasks.
          </p>
        ) : (
          <ol className={styles.turns}>
            {turns.map((turn) => (
              <Turn key={turn.key} turn={turn} />
            ))}
          </ol>
        )}
        {showCard && (
          <ConfirmCard
            key={card.key}
            taskId={card.taskId}
            summary={card.summary}
            onClose={closeCard}
            onTaskGone={onCardTaskGone}
          />
        )}
        {cardNotice && (
          <p role="alert" className={styles.alert}>
            {cardNotice}
          </p>
        )}
        {chat.notice && (
          <div role="alert" className={styles.alert}>
            {chat.notice.title && <p className={styles.alertTitle}>{chat.notice.title}</p>}
            <p>{chat.notice.detail}</p>
          </div>
        )}
      </section>

      {/* The streamed text is not a live region; the whole answer is announced once, when finished. */}
      <div role="status" className="visually-hidden">
        {chat.announcement}
      </div>

      <form className={styles.form} onSubmit={onSubmit} noValidate>
        <TextAreaField
          ref={fieldRef}
          label="Message"
          name="message"
          rows={3}
          maxLength={MESSAGE_MAX_LENGTH}
          value={chat.draft}
          onChange={(event) => chat.setDraft(event.target.value)}
          onKeyDown={onKeyDown}
          disabled={!online}
          aria-describedby={
            [
              blockedReason ? reasonId : null,
              length >= COUNTER_FROM ? counterId : null,
              disclaimerId,
            ]
              .filter(Boolean)
              .join(' ') || undefined
          }
        />
        <div className={styles.formRow}>
          {length >= COUNTER_FROM && (
            <p id={counterId} className={styles.muted}>
              {`${length} of ${MESSAGE_MAX_LENGTH} characters`}
            </p>
          )}
          {chat.isAnswering ? (
            <Button
              variant="secondary"
              onClick={() => {
                setStoppedId(live?.clientMessageId ?? null);
                chat.stop();
              }}
              className={styles.sendButton}
            >
              Stop
            </Button>
          ) : (
            <Button
              type="submit"
              disabled={!canSend}
              aria-describedby={blockedReason ? reasonId : undefined}
              className={styles.sendButton}
            >
              Send
            </Button>
          )}
        </div>
        {blockedReason && (
          <p id={reasonId} className={styles.muted}>
            {blockedReason}
          </p>
        )}
        <p id={disclaimerId} className={styles.disclaimer}>
          {DISCLAIMER} <Link to="/privacy">Privacy</Link>
        </p>
      </form>

      <Dialog open={clearOpen} onClose={closeClear} title="Clear the conversation?">
        <div className={formStyles.form}>
          <p>This deletes all messages of the conversation. Your tasks stay as they are.</p>
          {!online && <p className={formStyles.note}>{OFFLINE_MESSAGE}</p>}
          {clearError && (
            <p role="alert" className={formStyles.formError}>
              {clearError}
            </p>
          )}
          <div className={formStyles.actions}>
            <Button variant="danger" loading={clear.isPending} disabled={!online} onClick={onClear}>
              Clear
            </Button>
            <Button variant="secondary" onClick={closeClear}>
              Cancel
            </Button>
          </div>
        </div>
      </Dialog>
    </div>
  );
}
