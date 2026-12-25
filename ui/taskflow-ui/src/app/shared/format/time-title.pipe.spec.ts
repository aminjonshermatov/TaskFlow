import { TIME_TITLE_OPTIONS, formatTimeTitle } from './time-title.pipe';

describe('formatTimeTitle', () => {
  const timestamp = '2026-12-25T07:26:46.123Z';

  it('shows the full date, milliseconds, the offset and the IANA zone', () => {
    const format = new Intl.DateTimeFormat('ru-RU', {
      ...TIME_TITLE_OPTIONS,
      timeZone: 'Europe/Moscow',
    });

    const title = formatTimeTitle(format, timestamp);

    expect(title).toContain('2026');
    expect(title).toContain('10:26:46,123');
    expect(title).toContain('GMT+03:00');
    expect(title.endsWith('(Europe/Moscow)')).toBe(true);
  });

  it('formats the same instant in another zone', () => {
    const format = new Intl.DateTimeFormat('en-US', {
      ...TIME_TITLE_OPTIONS,
      timeZone: 'Asia/Tashkent',
    });

    const title = formatTimeTitle(format, timestamp);

    expect(title).toContain('12:26:46.123');
    expect(title).toContain('GMT+05:00');
    expect(title.endsWith('(Asia/Tashkent)')).toBe(true);
  });
});
