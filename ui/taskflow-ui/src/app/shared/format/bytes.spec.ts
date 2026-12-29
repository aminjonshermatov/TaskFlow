import { bytesFormatter } from './bytes';

describe('bytesFormatter', () => {
  const format = bytesFormatter('en');

  it('picks the largest decimal unit below 1000 and keeps one fraction digit', () => {
    expect([0, 999, 1000, 1_536_000, 104_857_600, 1_073_741_824].map(format)).toEqual([
      '0 byte',
      '999 byte',
      '1 kB',
      '1.5 MB',
      '104.9 MB',
      '1.1 GB',
    ]);
  });

  it('formats with the locale', () => {
    expect(bytesFormatter('de')(1_536_000)).toBe('1,5 MB');
  });
});
