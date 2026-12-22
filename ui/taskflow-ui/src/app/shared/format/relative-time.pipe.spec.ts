import { formatRelativeTime } from './relative-time.pipe';

describe('formatRelativeTime', () => {
  const format = new Intl.RelativeTimeFormat('en', { numeric: 'auto' });
  const seen = '2026-12-22T10:00:00Z';
  const at = (seconds: number): number => Date.parse(seen) + seconds * 1_000;

  it.each([
    [0, 'now'],
    [5, '5 seconds ago'],
    [90, '1 minute ago'],
    [7_200, '2 hours ago'],
  ])('%d s after the timestamp reads as %j', (seconds, expected) => {
    expect(formatRelativeTime(format, seen, at(seconds))).toBe(expected);
  });

  it('treats a timestamp slightly ahead of the browser clock as now', () => {
    expect(formatRelativeTime(format, seen, at(-3))).toBe('now');
  });
});
