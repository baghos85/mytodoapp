import { describe, expect, it } from 'vitest';
import {
  durationOptions,
  formatDurationLong,
  formatDurationShort,
  taskTimeLabel,
} from './taskTime';

describe('formatDuration', () => {
  it.each([
    [5, '5 min', '5 minutes'],
    [15, '15 min', '15 minutes'],
    [60, '1 h', '1 hour'],
    [61, '1 h 1 min', '1 hour 1 minute'],
    [90, '1 h 30 min', '1 hour 30 minutes'],
    [120, '2 h', '2 hours'],
    [1440, '24 h', '24 hours'],
  ])('FormatDuration_%i_ShortAndLong', (minutes, short, long) => {
    expect(formatDurationShort(minutes)).toBe(short);
    expect(formatDurationLong(minutes)).toBe(long);
  });
});

describe('durationOptions', () => {
  it('DurationOptions_StandardOrNone_ReturnsTheStandardList', () => {
    expect(durationOptions(null)).toEqual([15, 30, 45, 60, 90, 120, 180, 240, 360, 480, 720, 1440]);
    expect(durationOptions(90)).toEqual(durationOptions(null));
  });

  it('DurationOptions_OtherValue_AddsItInOrder', () => {
    expect(durationOptions(25).slice(0, 3)).toEqual([15, 25, 30]);
    expect(durationOptions(5)[0]).toBe(5);
  });
});

describe('taskTimeLabel', () => {
  it('TaskTimeLabel_WithDuration_VisibleShortSpokenLong', () => {
    expect(taskTimeLabel('09:30', 60, 'en-GB')).toEqual({
      visible: '09:30 · 1 h',
      spoken: 'at 09:30 for 1 hour',
    });
  });

  it('TaskTimeLabel_WithoutDuration_TimeOnly', () => {
    expect(taskTimeLabel('18:05', null, 'en-GB')).toEqual({
      visible: '18:05',
      spoken: 'at 18:05',
    });
  });
});
