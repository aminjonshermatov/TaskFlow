import type { JobLogPageHttpResponse } from '@core/api/generated/models/job-log-page-http-response';
import { type FetchLogPage, archivedLines, byAttempt, formatLog, withLoaded } from './log-export';
import { type LogKey, type LogLine, compareKeys } from './log-window';

function line(
  attempt: number,
  seq: number,
  text = `a${String(attempt)} line ${String(seq)}`,
): LogLine {
  return {
    attempt,
    seq,
    stream: 'stdout',
    text,
    ts: `2026-12-25T10:00:${String(seq % 60).padStart(2, '0')}.000Z`,
  };
}

// The archive API: lines strictly before the cursor, the newest `limit` of them, oldest first.
function archive(
  lines: readonly LogLine[],
  limit: number,
): { fetch: FetchLogPage; calls: number[] } {
  const calls: number[] = [];
  const fetch: FetchLogPage = (before: LogKey | undefined) => {
    calls.push(calls.length);
    const older = before === undefined ? lines : lines.filter((l) => compareKeys(l, before) < 0);
    const page = older.slice(-limit);
    const first = page[0];
    const response: JobLogPageHttpResponse = {
      lines: [...page],
      nextBefore:
        older.length > page.length && first !== undefined
          ? { attempt: first.attempt, seq: first.seq }
          : null,
    };
    return Promise.resolve(response);
  };
  return { fetch, calls };
}

describe('archivedLines', () => {
  const all = [
    ...Array.from({ length: 30 }, (_, i) => line(1, i)),
    ...Array.from({ length: 100 }, (_, i) => line(2, i)),
    ...Array.from({ length: 10 }, (_, i) => line(3, i)),
  ];

  it('reads every page of the archive, not only what the terminal shows', async () => {
    const { fetch, calls } = archive(all, 7);

    const lines = await archivedLines(fetch);

    expect(lines).toEqual(all);
    expect(calls.length).toBe(Math.ceil(all.length / 7));
  });

  it('reads one attempt from right after it and stops once older attempts begin', async () => {
    const { fetch, calls } = archive(all, 25);

    const lines = await archivedLines(fetch, 2);

    expect(lines).toEqual(all.filter((l) => l.attempt === 2));
    expect(calls.length).toBe(5);
  });
});

describe('withLoaded', () => {
  it('downloads all 100 archived lines when the terminal holds only 30, plus lines not archived yet', () => {
    const archived = Array.from({ length: 100 }, (_, i) => line(1, i));
    const inTerminal = [...archived.slice(70), line(1, 100), line(1, 101), line(2, 0)];

    const lines = withLoaded(archived, inTerminal, 1);

    expect(lines.map((l) => l.seq)).toEqual(Array.from({ length: 102 }, (_, i) => i));
  });
});

describe('formatLog', () => {
  it('ends every line with a newline and keeps escape sequences', () => {
    const lines = [line(1, 0, '\x1b[31mred\x1b[0m'), line(1, 1, 'with newline\n')];

    expect(formatLog(lines, false)).toBe('\x1b[31mred\x1b[0m\nwith newline\n');
    expect(formatLog(lines.slice(0, 1), true)).toBe(
      '2026-12-25T10:00:00.000Z \x1b[31mred\x1b[0m\n',
    );
  });
});

describe('byAttempt', () => {
  it('groups lines by attempt in order', () => {
    const grouped = byAttempt([line(1, 0), line(1, 1), line(2, 0)]);

    expect([...grouped.keys()]).toEqual([1, 2]);
    expect(grouped.get(1)?.map((l) => l.seq)).toEqual([0, 1]);
  });
});
