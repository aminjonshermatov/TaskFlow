import { formatDuration } from './duration';

describe('formatDuration', () => {
  it('shows seconds, minutes with seconds and hours with minutes', () => {
    expect(formatDuration(4_900)).toBe('4 с');
    expect(formatDuration(125_000)).toBe('2 мин 5 с');
    expect(formatDuration(3_725_000)).toBe('1 ч 2 мин');
  });

  it('never goes below zero', () => {
    expect(formatDuration(-500)).toBe('0 с');
  });
});
