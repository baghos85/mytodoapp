import { describe, expect, it } from 'vitest';
import { parseAssistantEvent, SseParser } from './sse';

function collect(pieces: string[], end = false): string[] {
  const events: string[] = [];
  const parser = new SseParser((data) => events.push(data));
  for (const piece of pieces) parser.push(piece);
  if (end) parser.end();
  return events;
}

/** Every way of cutting `text` in two. */
function allSplits(text: string): [string, string][] {
  return Array.from({ length: text.length + 1 }, (_, i) => [text.slice(0, i), text.slice(i)]);
}

const STREAM =
  'data: {"type":"textDelta","text":"I added "}\n\n' +
  'data: {"type":"dataChanged","resources":["tasks","lists"]}\n\n' +
  'data: {"type":"done","turnId":"t1"}\n\n';

const EXPECTED = [
  '{"type":"textDelta","text":"I added "}',
  '{"type":"dataChanged","resources":["tasks","lists"]}',
  '{"type":"done","turnId":"t1"}',
];

describe('SseParser', () => {
  it('Push_WholeStream_PassesEachEventInOrder', () => {
    expect(collect([STREAM])).toEqual(EXPECTED);
  });

  it('Push_SplitAtEveryPosition_GivesTheSameEvents', () => {
    for (const [a, b] of allSplits(STREAM)) {
      expect(collect([a, b])).toEqual(EXPECTED);
    }
  });

  it('Push_OneCharacterAtATime_GivesTheSameEvents', () => {
    expect(collect([...STREAM])).toEqual(EXPECTED);
  });

  it('Push_EventBeforeBlankLine_IsNotPassedYet', () => {
    const events: string[] = [];
    const parser = new SseParser((data) => events.push(data));
    parser.push('data: {"type":"done","turnId":"t1"}\n');
    expect(events).toEqual([]);
    parser.push('\n');
    expect(events).toEqual(['{"type":"done","turnId":"t1"}']);
  });

  it.each([
    ['CRLF', '\r\n'],
    ['CR', '\r'],
  ])('Push_%sLineEnds_SplitAnywhere_GivesTheSameEvents', (_name, eol) => {
    const stream = STREAM.replaceAll('\n', eol);
    expect(collect([stream])).toEqual(EXPECTED);
    for (const [a, b] of allSplits(stream)) {
      expect(collect([a, b])).toEqual(EXPECTED);
    }
  });

  it('Push_EmptyPieceBetweenCarriageReturnAndLineFeed_KeepsOneLineEnd', () => {
    expect(collect(['data: a\r', '', '\ndata: b\r\n\r\n'])).toEqual(['a\nb']);
  });

  it('Push_MultipleDataLines_JoinsThemWithNewLine', () => {
    expect(collect(['data: a\ndata:b\ndata\n\n'])).toEqual(['a\nb\n']);
  });

  it('Push_CommentsOtherFieldsAndEmptyEvents_AreIgnored', () => {
    expect(
      collect([': ping\n\nevent: message\nid: 1\nretry: 10\ndata: x\n\n\n\nevent: only\n\n']),
    ).toEqual(['x']);
  });

  it('End_UnfinishedEvent_IsDropped', () => {
    expect(collect(['data: x\n\ndata: {"type":"done"', '}\n'], true)).toEqual(['x']);
  });
});

describe('parseAssistantEvent', () => {
  it.each([
    ['{"type":"textDelta","text":"Hi"}', { type: 'textDelta', text: 'Hi' }],
    [
      '{"type":"toolCalled","tool":"create_task","status":"succeeded"}',
      { type: 'toolCalled', tool: 'create_task', status: 'succeeded' },
    ],
    [
      '{"type":"dataChanged","resources":["tasks","lists"]}',
      { type: 'dataChanged', resources: ['tasks', 'lists'] },
    ],
    [
      '{"type":"confirmationRequired","action":"deleteTask","taskId":"t","summary":"Delete \\"Milk\\" (Inbox)?"}',
      {
        type: 'confirmationRequired',
        action: 'deleteTask',
        taskId: 't',
        summary: 'Delete "Milk" (Inbox)?',
      },
    ],
    [
      '{"type":"error","title":"The assistant is busy","detail":"Please try again in a minute."}',
      { type: 'error', title: 'The assistant is busy', detail: 'Please try again in a minute.' },
    ],
    ['{"type":"done","turnId":"t1"}', { type: 'done', turnId: 't1' }],
  ])('ParseAssistantEvent_KnownEvent_ReturnsIt: %s', (data, expected) => {
    expect(parseAssistantEvent(data)).toEqual(expected);
  });

  it('ParseAssistantEvent_UnknownFields_AreDropped', () => {
    expect(parseAssistantEvent('{"type":"textDelta","text":"Hi","extra":1}')).toEqual({
      type: 'textDelta',
      text: 'Hi',
    });
  });

  it.each([
    '{"type":"ping"}',
    '{"text":"no type"}',
    '{"type":"textDelta"}',
    '{"type":"toolCalled","tool":"x","status":"maybe"}',
    '{"type":"confirmationRequired","action":"deleteList","taskId":"t","summary":"s"}',
    'not json',
    '[1,2]',
    'null',
  ])('ParseAssistantEvent_UnknownOrMalformed_ReturnsNull: %s', (data) => {
    expect(parseAssistantEvent(data)).toBeNull();
  });
});
