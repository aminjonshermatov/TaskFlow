import { parseAnsi, stripAnsi } from './ansi';

const ESC = '\x1b';

describe('parseAnsi', () => {
  it('returns plain text as one unstyled segment', () => {
    expect(parseAnsi('hello')).toEqual([{ text: 'hello', className: '', style: null }]);
  });

  it('maps the 16 colors to palette variables and resets', () => {
    const segments = parseAnsi(`${ESC}[31merror${ESC}[0m ok ${ESC}[92mgreen`);

    expect(segments).toEqual([
      { text: 'error', className: '', style: 'color: var(--tf-ansi-1, currentColor)' },
      { text: ' ok ', className: '', style: null },
      { text: 'green', className: '', style: 'color: var(--tf-ansi-10, currentColor)' },
    ]);
  });

  it('supports 256 colors and truecolor for foreground and background', () => {
    const [cube, gray, rgb] = parseAnsi(
      `${ESC}[38;5;196mA${ESC}[0;48;5;244mB${ESC}[0;38;2;10;20;30mC`,
    );

    expect(cube?.style).toBe('color: rgb(255, 0, 0)');
    expect(gray?.style).toBe('background-color: rgb(128, 128, 128)');
    expect(rgb?.style).toBe('color: rgb(10, 20, 30)');
  });

  it('keeps bold, dim, italic and underline until they are turned off', () => {
    const segments = parseAnsi(`${ESC}[1;3;4mx${ESC}[22my${ESC}[23;24mz`);

    expect(segments.map((s) => [s.text, s.className])).toEqual([
      ['x', 'tf-ansi--bold tf-ansi--italic tf-ansi--underline'],
      ['y', 'tf-ansi--italic tf-ansi--underline'],
      ['z', ''],
    ]);
  });

  it('swaps colors for inverse, with the terminal colors as defaults', () => {
    expect(parseAnsi(`${ESC}[7mx`)[0]?.style).toBe(
      'color: var(--tf-log-background); background-color: var(--tf-log-stdout)',
    );
  });

  it('drops cursor movement, screen clearing and OSC titles', () => {
    expect(parseAnsi(`${ESC}[2K${ESC}[1Gdone${ESC}]0;title\x07!`)).toEqual([
      { text: 'done!', className: '', style: null },
    ]);
  });

  it('cuts at the visible length, not counting escape sequences', () => {
    const segments = parseAnsi(`${ESC}[31m${'a'.repeat(5)}${ESC}[0m${'b'.repeat(5)}`, 7);

    expect(segments.map((s) => s.text).join('')).toBe('aaaaabb…');
  });

  it('merges neighbours with the same style', () => {
    expect(parseAnsi(`a${ESC}[0mb${ESC}[39mc`)).toEqual([
      { text: 'abc', className: '', style: null },
    ]);
  });
});

describe('stripAnsi', () => {
  it('removes every escape sequence and keeps the text', () => {
    expect(stripAnsi(`${ESC}[1;31mred${ESC}[0m plain`)).toBe('red plain');
    expect(stripAnsi('no escapes')).toBe('no escapes');
  });
});
