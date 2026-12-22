import { formatDuration } from './duration';

describe('formatDuration', () => {
  const numbers = (text: string): string => text.replace(/\D+/g, ' ').trim();

  it('shows seconds, minutes with seconds and hours with minutes', () => {
    expect(numbers(formatDuration(4_900))).toBe('4');
    expect(numbers(formatDuration(125_000))).toBe('2 5');
    expect(numbers(formatDuration(3_725_000))).toBe('1 2');
  });

  it('uses different units for seconds, minutes and hours', () => {
    const units = (text: string): string => text.replace(/[\d\s]+/g, ' ').trim();

    expect(
      new Set([
        units(formatDuration(1_000)),
        units(formatDuration(61_000)),
        units(formatDuration(3_660_000)),
      ]).size,
    ).toBe(3);
  });

  it('never goes below zero', () => {
    expect(numbers(formatDuration(-500))).toBe('0');
  });
});
