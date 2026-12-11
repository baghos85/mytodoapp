/** Contract of the assistant endpoints (SPEC 11.4) and its stream events (SPEC 11.5). */

/** `POST /assistant/messages` body (endpoint 22). */
export interface SendMessageRequest {
  /** Made by the client once per message (`crypto.randomUUID()`), reused only to resend after a lost request. */
  clientMessageId: string;
  /** 1–2000 characters after trimming. */
  message: string;
  /** The browser's IANA time zone. */
  timeZone: string;
}

/** Maximum message length after trimming (SPEC 11.3, 11.4). */
export const MESSAGE_MAX_LENGTH = 2000;

export type AssistantLimit = 'user' | 'app';

/** `GET /assistant/status` (endpoint 25). */
export interface AssistantStatusDto {
  available: boolean;
  /** 0–100, rounded down; never money. */
  usedPercent: number;
  limitReached: AssistantLimit | null;
  /** ISO 8601 UTC, the start of the next month; `null` when not available. */
  resetsAt: string | null;
}

export type AssistantTurnStatus = 'running' | 'completed' | 'failed' | 'interrupted';

/** The live delete card (SPEC 11.6): `summary` is written by the server from the stored task. */
export interface ConfirmationDto {
  action: 'deleteTask';
  taskId: string;
  summary: string;
}

/** One stored turn: a user message and its answer (SPEC 11.3, 11.4 endpoint 23). */
export interface AssistantTurnDto {
  id: string;
  clientMessageId: string;
  userText: string;
  assistantText: string;
  /** Names of the write tools that succeeded, e.g. `create_task`. */
  actionsDone: string[];
  status: AssistantTurnStatus;
  /** Only on the last turn, while its task still exists and is the user's. */
  confirmation: ConfirmationDto | null;
  createdAt: string;
}

/** `GET /assistant/conversation` (endpoint 23): oldest first, at most 25. */
export interface ConversationDto {
  turns: AssistantTurnDto[];
}

export interface TextDeltaEvent {
  type: 'textDelta';
  text: string;
}

export interface ToolCalledEvent {
  type: 'toolCalled';
  tool: string;
  status: 'succeeded' | 'failed';
}

export interface DataChangedEvent {
  type: 'dataChanged';
  resources: string[];
}

export interface ConfirmationRequiredEvent {
  type: 'confirmationRequired';
  action: 'deleteTask';
  taskId: string;
  summary: string;
}

export interface ErrorEvent {
  type: 'error';
  title: string;
  detail: string;
}

export interface DoneEvent {
  type: 'done';
  turnId: string;
}

/** The known events of the stream (SPEC 11.5). Unknown types and fields are ignored. */
export type AssistantEvent =
  | TextDeltaEvent
  | ToolCalledEvent
  | DataChangedEvent
  | ConfirmationRequiredEvent
  | ErrorEvent
  | DoneEvent;

/**
 * How a stream ended: with `done`, with an `error` event, or with neither (the connection was lost; the
 * client loads the conversation, SPEC 11.5).
 */
export type StreamEnd = 'done' | 'error' | 'lost';
