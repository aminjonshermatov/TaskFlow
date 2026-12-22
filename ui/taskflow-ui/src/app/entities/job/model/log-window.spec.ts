import {
  EMPTY_LOG_WINDOW,
  type LogLine,
  type LogWindow,
  MAX_RENDERED_CHARS,
  anchoredScrollTop,
  applyCatchUp,
  applyLive,
  applyOlder,
  buildRows,
  displayText,
  follows,
  linesFromEvent,
  keepNewest,
  lowerBound,
  mergeLines,
  reattach,
  sortLines,
} from './log-window';

function line(attempt: number, seq: number, text = `${String(attempt)}.${String(seq)}`): LogLine {
  return { attempt, seq, stream: 'stdout', ts: '2026-12-22T10:00:00Z', text };
}

function range(attempt: number, from: number, to: number): LogLine[] {
  return Array.from({ length: to - from + 1 }, (_, index) => line(attempt, from + index));
}

const keys = (lines: readonly LogLine[]): string[] =>
  lines.map((item) => `${String(item.attempt)}:${String(item.seq)}`);

function windowOf(overrides: Partial<LogWindow>): LogWindow {
  return { ...EMPTY_LOG_WINDOW, ...overrides };
}

function frozen(lines: readonly LogLine[]): readonly LogLine[] {
  return Object.freeze(lines.map((item) => Object.freeze({ ...item })));
}

function frozenWindow(overrides: Partial<LogWindow>): LogWindow {
  const window = windowOf(overrides);
  return Object.freeze({ ...window, lines: frozen(window.lines), tail: frozen(window.tail) });
}

const ROW = 20;

describe('log window', () => {
  it('expands an SSE batch into lines with seq = firstSeq + index', () => {
    const lines = linesFromEvent({
      attempt: 2,
      firstSeq: 10,
      lines: [
        { stream: 'stdout', ts: 't', text: 'a' },
        { stream: 'stderr', ts: 't', text: 'b' },
      ],
    });

    expect(lines.map((item) => [item.attempt, item.seq, item.stream, item.text])).toEqual([
      [2, 10, 'stdout', 'a'],
      [2, 11, 'stderr', 'b'],
    ]);
  });

  describe('mergeLines', () => {
    it('appends newer lines and drops repeats by (attempt, seq)', () => {
      const a = range(1, 0, 2);

      expect(keys(mergeLines(a, [line(1, 2), line(1, 3)]))).toEqual(['1:0', '1:1', '1:2', '1:3']);
    });

    it('returns the same array when nothing is new, so nothing re-renders', () => {
      const a = range(1, 0, 5);

      expect(mergeLines(a, [line(1, 1), line(1, 4)])).toBe(a);
    });

    it('never hands back the incoming array, so callers can reuse their buffers', () => {
      const incoming = range(1, 0, 2);

      const merged = mergeLines([], incoming);
      incoming.length = 0;

      expect(keys(merged)).toEqual(['1:0', '1:1', '1:2']);
    });

    it('interleaves a late batch of a previous attempt by key', () => {
      const merged = mergeLines([line(1, 0), line(2, 0)], [line(1, 1), line(1, 2)]);

      expect(keys(merged)).toEqual(['1:0', '1:1', '1:2', '2:0']);
    });

    it('joins a history page with live lines that overlap it', () => {
      const merged = mergeLines(range(1, 5, 9), range(1, 0, 6));

      expect(keys(merged)).toEqual(keys(range(1, 0, 9)));
    });
  });

  it('knows when one line directly follows another', () => {
    expect(follows(line(1, 4), line(1, 5))).toBe(true);
    expect(follows(line(1, 4), line(2, 0))).toBe(true);
    expect(follows(line(1, 4), line(1, 6))).toBe(false);
    expect(follows(line(1, 4), line(2, 3))).toBe(false);
  });

  describe('live lines', () => {
    it('evicts from the top while the user reads the tail', () => {
      const window = applyLive(
        windowOf({ lines: range(1, 0, 4), historyDone: true }),
        range(1, 5, 7),
        'top',
        5,
      );

      expect(keys(window.lines)).toEqual(keys(range(1, 3, 7)));
      expect(window.historyDone).toBe(false);
      expect(window.atTail).toBe(true);
    });

    it('evicts from the bottom while the user reads history and keeps the newest in the tail', () => {
      const window = applyLive(windowOf({ lines: range(1, 0, 4) }), range(1, 5, 10), 'bottom', 10);

      expect(keys(window.lines)).toEqual(keys(range(1, 0, 7)));
      expect(keys(window.tail)).toEqual(keys(range(1, 9, 10)));
      expect(window.atTail).toBe(false);
    });

    it('collects lines into the bounded tail while detached', () => {
      const detached = windowOf({ lines: range(1, 0, 7), tail: range(1, 8, 9), atTail: false });

      const window = applyLive(detached, range(1, 10, 15), 'bottom', 10);

      expect(keys(window.lines)).toEqual(keys(range(1, 0, 7)));
      expect(keys(window.tail)).toEqual(keys(range(1, 14, 15)));
    });
  });

  describe('history pages', () => {
    it('prepends a page and remembers when the archive is over', () => {
      const window = applyOlder(windowOf({ lines: range(1, 5, 9) }), range(1, 0, 4), true, 20);

      expect(keys(window.lines)).toEqual(keys(range(1, 0, 9)));
      expect(window.historyDone).toBe(true);
    });

    it('evicts the bottom on overflow and moves the newest of it to the tail', () => {
      const window = applyOlder(windowOf({ lines: range(1, 5, 9) }), range(1, 0, 4), false, 6);

      expect(keys(window.lines)).toEqual(keys(range(1, 0, 4)));
      expect(keys(window.tail)).toEqual(keys(range(1, 9, 9)));
      expect(window.atTail).toBe(false);
    });
  });

  it('never keeps more than the limit in the window and the tail together', () => {
    const max = 50;
    let window = applyCatchUp(EMPTY_LOG_WINDOW, range(1, 1_000, 1_039), null, false, false, max);
    let next = 1_040;
    for (let step = 0; step < 30; step++) {
      window = applyLive(window, range(1, next, next + 6), step % 3 === 0 ? 'top' : 'bottom', max);
      next += 7;
      const first = window.lines[0];
      if (first !== undefined && first.seq > 0) {
        const from = Math.max(0, first.seq - 9);
        window = applyOlder(window, range(1, from, first.seq - 1), from === 0, max);
      }
      expect(window.lines.length + window.tail.length).toBeLessThanOrEqual(max);
    }
    expect(keys(reattach(window, max).lines).length).toBeLessThanOrEqual(max);
  });

  describe('reattach', () => {
    it('glues the window and the tail back when they are contiguous', () => {
      const detached = windowOf({ lines: range(1, 0, 4), tail: range(1, 5, 7), atTail: false });

      const window = reattach(detached, 6);

      expect(keys(window.lines)).toEqual(keys(range(1, 2, 7)));
      expect(window.atTail).toBe(true);
      expect(window.tail).toEqual([]);
    });

    it('keeps only the tail when lines between them were dropped', () => {
      const detached = windowOf({ lines: range(1, 0, 4), tail: range(1, 9, 12), atTail: false });

      expect(keys(reattach(detached).lines)).toEqual(keys(range(1, 9, 12)));
    });
  });

  describe('catch-up after (re)connect', () => {
    it('fills the gap when the pages reached the last line seen before the drop', () => {
      const before = windowOf({ lines: [...range(1, 0, 4), ...range(1, 20, 21)] });

      const window = applyCatchUp(before, range(1, 3, 19), line(1, 4), true, false);

      expect(keys(window.lines)).toEqual(keys(range(1, 0, 21)));
    });

    it('drops the old part when the gap was too long to fill', () => {
      const before = windowOf({ lines: [...range(1, 0, 4), ...range(1, 900, 901)] });

      const window = applyCatchUp(before, range(1, 500, 899), line(1, 4), false, false);

      expect(keys(window.lines)).toEqual(keys(range(1, 500, 901)));
      expect(window.historyDone).toBe(false);
    });

    it('takes the first page as is on the first open', () => {
      const window = applyCatchUp(EMPTY_LOG_WINDOW, range(1, 0, 3), null, false, true);

      expect(keys(window.lines)).toEqual(keys(range(1, 0, 3)));
      expect(window.historyDone).toBe(true);
    });
  });

  describe('rows', () => {
    it('has one row per line and an end marker at the tail', () => {
      const rows = buildRows(
        windowOf({ lines: [line(1, 0), line(1, 1)], historyDone: true }),
        'failed',
      );

      expect(rows.map((row) => row.kind)).toEqual(['line', 'line', 'end']);
    });

    it('shows no end marker while detached from the tail', () => {
      const rows = buildRows(windowOf({ lines: [line(1, 0)], atTail: false }), 'failed');

      expect(rows.map((row) => row.kind)).toEqual(['line']);
    });

    it('reuses row objects for unchanged lines', () => {
      const lines = range(1, 0, 2);

      const first = buildRows(windowOf({ lines }), null);
      const second = buildRows(windowOf({ lines: [...lines, line(1, 3)] }), null);

      expect(second[0]).toBe(first[0]);
    });
  });

  it('renders carriage returns like a terminal and cuts very long lines', () => {
    expect(displayText('10%\r50%\r100%\n')).toBe('100%');
    expect(displayText('x'.repeat(MAX_RENDERED_CHARS + 10))).toHaveLength(MAX_RENDERED_CHARS + 1);
  });

  describe('inputs are never changed in place', () => {
    it('merges, sorts and trims frozen arrays', () => {
      expect(keys(mergeLines(frozen(range(1, 0, 2)), frozen([line(1, 1), line(1, 5)])))).toEqual(
        keys([...range(1, 0, 2), line(1, 5)]),
      );
      expect(keys(sortLines(frozen([line(1, 2), line(1, 0)])))).toEqual(['1:0', '1:2']);
      expect(keepNewest(frozen(range(1, 0, 4)), 2)).toHaveLength(2);
    });

    it('applies live lines, history, catch-up and reattach to frozen windows', () => {
      const max = 10;
      const attached = frozenWindow({ lines: range(1, 0, 7) });
      expect(applyLive(attached, frozen(range(1, 8, 12)), 'top', max).lines).toHaveLength(max);
      expect(applyLive(attached, frozen(range(1, 8, 12)), 'bottom', max).atTail).toBe(false);
      const detached = frozenWindow({
        lines: range(1, 5, 12),
        tail: range(1, 20, 21),
        atTail: false,
      });
      expect(applyLive(detached, frozen([line(1, 22)]), 'bottom', max).tail).toHaveLength(2);
      expect(applyOlder(attached, frozen(range(1, -4, -1)), true, max).lines).toHaveLength(8);
      expect(reattach(detached, max).atTail).toBe(true);
      expect(
        applyCatchUp(attached, frozen(range(1, 6, 9)), line(1, 7), true, false, max).lines,
      ).toHaveLength(10);
      expect(
        applyCatchUp(attached, frozen(range(1, 9, 9)), line(1, 3), false, true, max).lines,
      ).toHaveLength(5);
    });
  });

  describe('scroll anchor', () => {
    const rowsOf = (lines: readonly LogLine[]) => buildRows(windowOf({ lines }), null);

    it('finds the first row at or after a key, the end marker counting as the last', () => {
      const rows = buildRows(
        windowOf({ lines: [line(1, 0), line(1, 2), line(2, 0)] }),
        'succeeded',
      );
      expect(lowerBound(rows, line(1, 2))).toBe(1);
      expect(lowerBound(rows, line(1, 1))).toBe(1);
      expect(lowerBound(rows, line(1, 9))).toBe(2);
      expect(lowerBound(rows, line(3, 0))).toBe(3);
    });

    it('keeps the anchored row in place when lines are added below it', () => {
      const before = rowsOf(range(1, 0, 99));
      const after = rowsOf(range(1, 0, 120));
      expect(anchoredScrollTop({ rows: before, index: 50, within: 7 }, after, ROW)).toBe(
        50 * ROW + 7,
      );
    });

    it('moves with the rows when history is prepended above', () => {
      const before = rowsOf(range(1, 100, 199));
      const after = rowsOf(range(1, 0, 199));
      expect(anchoredScrollTop({ rows: before, index: 10, within: 0 }, after, ROW)).toBe(110 * ROW);
    });

    it('keeps the anchored row in place when rows above it are evicted', () => {
      const before = rowsOf(range(1, 0, 99));
      const after = rowsOf(range(1, 30, 130));
      expect(anchoredScrollTop({ rows: before, index: 50, within: 5 }, after, ROW)).toBe(
        20 * ROW + 5,
      );
    });

    it('moves the view by less than a row when the anchored row itself is evicted', () => {
      const before = rowsOf(range(1, 0, 99));
      const after = rowsOf(range(1, 51, 130));
      const anchor = { rows: before, index: 50, within: 5 };

      const top = anchoredScrollTop(anchor, after, ROW) ?? Number.NaN;

      expect(top).toBe(0);
      const survivorOnScreenBefore = 51 * ROW - (50 * ROW + anchor.within);
      const survivorOnScreenAfter = 0 * ROW - top;
      const shift = survivorOnScreenBefore - survivorOnScreenAfter;
      expect(shift).toBeGreaterThan(0);
      expect(shift).toBeLessThan(ROW);
    });

    it('gives up when nothing at or after the anchor is left', () => {
      const before = rowsOf(range(1, 0, 99));
      expect(
        anchoredScrollTop({ rows: before, index: 50, within: 0 }, rowsOf(range(1, 0, 10)), ROW),
      ).toBeNull();
    });
  });
});
