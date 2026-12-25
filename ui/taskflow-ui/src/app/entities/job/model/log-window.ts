import type { JobLogEventHttpResponse } from '@core/api/generated/models/job-log-event-http-response';
import type { JobLogLineHttpResponse } from '@core/api/generated/models/job-log-line-http-response';
import { type AnsiSegment, hasEscapes, parseAnsi, stripAnsi } from '@shared/ansi/ansi';

export type LogLine = JobLogLineHttpResponse;
export type LogKey = Pick<LogLine, 'attempt' | 'seq'>;
export type EvictSide = 'top' | 'bottom';

export const MAX_LOG_LINES = 10_000;
export const MAX_RENDERED_CHARS = 2_000;
export const TAIL_SHARE = 5;

export function tailLimit(max: number): number {
  return Math.max(1, Math.floor(max / TAIL_SHARE));
}

function detach(
  window: LogWindow,
  lines: readonly LogLine[],
  exhausted: boolean,
  max: number,
): LogWindow {
  const keep = max - tailLimit(max);
  const evicted = lines.slice(keep);
  return {
    lines: lines.slice(0, keep),
    tail: keepNewest(mergeLines(evicted, window.tail), tailLimit(max)),
    atTail: false,
    historyDone: exhausted,
  };
}

export interface LogWindow {
  readonly lines: readonly LogLine[];
  readonly tail: readonly LogLine[];
  readonly atTail: boolean;
  readonly historyDone: boolean;
}

export const EMPTY_LOG_WINDOW: LogWindow = {
  lines: [],
  tail: [],
  atTail: true,
  historyDone: false,
};

// The functions below may return one of their inputs unchanged: never mutate an array after passing it in.
export function compareKeys(a: LogKey, b: LogKey): number {
  return a.attempt === b.attempt ? a.seq - b.seq : a.attempt - b.attempt;
}

export function linesFromEvent(event: JobLogEventHttpResponse): LogLine[] {
  return event.lines.map((line, index) => ({
    attempt: event.attempt,
    seq: event.firstSeq + index,
    stream: line.stream,
    ts: line.ts,
    text: line.text,
  }));
}

export function sortLines(lines: readonly LogLine[]): readonly LogLine[] {
  return lines.every(
    (line, index) => index === 0 || compareKeys(lines[index - 1] ?? line, line) < 0,
  )
    ? lines
    : [...lines].sort(compareKeys);
}

export function mergeLines(a: readonly LogLine[], b: readonly LogLine[]): readonly LogLine[] {
  if (b.length === 0) {
    return a;
  }
  if (a.length === 0) {
    const unique = dedupeSorted(b);
    return unique === b ? [...b] : unique;
  }
  const lastOfA = a[a.length - 1];
  const firstOfB = b[0];
  if (lastOfA !== undefined && firstOfB !== undefined && compareKeys(lastOfA, firstOfB) < 0) {
    return [...a, ...dedupeSorted(b)];
  }
  const merged: LogLine[] = [];
  let i = 0;
  let j = 0;
  let added = false;
  while (i < a.length || j < b.length) {
    const left = a[i];
    const right = b[j];
    if (right === undefined || (left !== undefined && compareKeys(left, right) < 0)) {
      if (left !== undefined) {
        merged.push(left);
      }
      i++;
    } else if (left === undefined || compareKeys(right, left) < 0) {
      pushUnique(merged, right);
      added = true;
      j++;
    } else {
      merged.push(left);
      i++;
      j++;
    }
  }
  return added ? merged : a;
}

function pushUnique(lines: LogLine[], line: LogLine): void {
  const last = lines[lines.length - 1];
  if (last === undefined || compareKeys(last, line) !== 0) {
    lines.push(line);
  }
}

function dedupeSorted(lines: readonly LogLine[]): readonly LogLine[] {
  const result: LogLine[] = [];
  for (const line of lines) {
    pushUnique(result, line);
  }
  return result.length === lines.length ? lines : result;
}

export function keepNewest(lines: readonly LogLine[], max: number): readonly LogLine[] {
  return lines.length > max ? lines.slice(lines.length - max) : lines;
}

export function follows(previous: LogKey, next: LogKey): boolean {
  return previous.attempt === next.attempt
    ? next.seq === previous.seq + 1
    : next.attempt > previous.attempt && next.seq === 0;
}

export function applyLive(
  window: LogWindow,
  batch: readonly LogLine[],
  evict: EvictSide,
  max = MAX_LOG_LINES,
): LogWindow {
  if (batch.length === 0) {
    return window;
  }
  const sorted = sortLines(batch);
  if (!window.atTail) {
    return { ...window, tail: keepNewest(mergeLines(window.tail, sorted), tailLimit(max)) };
  }
  const lines = mergeLines(window.lines, sorted);
  if (lines === window.lines) {
    return window;
  }
  if (lines.length <= max) {
    return { ...window, lines };
  }
  if (evict === 'top') {
    return { ...window, lines: keepNewest(lines, max), historyDone: false };
  }
  return detach(window, lines, window.historyDone, max);
}

export function applyOlder(
  window: LogWindow,
  page: readonly LogLine[],
  exhausted: boolean,
  max = MAX_LOG_LINES,
): LogWindow {
  const lines = mergeLines(window.lines, sortLines(page));
  const limit = window.atTail ? max : max - tailLimit(max);
  if (lines.length <= limit) {
    return { ...window, lines, historyDone: exhausted };
  }
  return detach(window, lines, exhausted, max);
}

export function reattach(window: LogWindow, max = MAX_LOG_LINES): LogWindow {
  if (window.atTail) {
    return window;
  }
  const lastKept = window.lines[window.lines.length - 1];
  const firstTail = window.tail[0];
  const contiguous =
    lastKept === undefined ||
    firstTail === undefined ||
    compareKeys(firstTail, lastKept) <= 0 ||
    follows(lastKept, firstTail);
  const lines = contiguous ? keepNewest(mergeLines(window.lines, window.tail), max) : window.tail;
  return {
    lines,
    tail: [],
    atTail: true,
    historyDone: window.historyDone && lines.length === window.lines.length + window.tail.length,
  };
}

export function applyCatchUp(
  window: LogWindow,
  fetched: readonly LogLine[],
  gapAfter: LogKey | null,
  reachedGap: boolean,
  exhausted: boolean,
  max = MAX_LOG_LINES,
): LogWindow {
  const sorted = sortLines(fetched);
  if (gapAfter === null || reachedGap) {
    const lines = mergeLines(window.lines, sorted);
    const overflow = lines.length > max;
    return {
      ...window,
      lines: keepNewest(lines, max),
      historyDone: overflow ? false : gapAfter === null ? exhausted : window.historyDone,
    };
  }
  const newer = window.lines.filter((line) => compareKeys(line, gapAfter) > 0);
  return {
    ...window,
    lines: keepNewest(mergeLines(sorted, newer), max),
    historyDone: exhausted,
  };
}

export type LogRow =
  | {
      readonly kind: 'line';
      readonly key: string;
      readonly line: LogLine;
      readonly text: string;
      readonly segments: readonly AnsiSegment[] | null;
      readonly title: string | null;
    }
  | { readonly kind: 'end'; readonly key: string; readonly status: string };

function visiblePart(text: string): string {
  const withoutNewline = text.endsWith('\n') ? text.slice(0, -1) : text;
  const lastReturn = withoutNewline.lastIndexOf('\r');
  return lastReturn === -1 ? withoutNewline : withoutNewline.slice(lastReturn + 1);
}

export function displayText(text: string): string {
  const visible = stripAnsi(visiblePart(text));
  return visible.length > MAX_RENDERED_CHARS ? `${visible.slice(0, MAX_RENDERED_CHARS)}…` : visible;
}

export function displaySegments(text: string): readonly AnsiSegment[] | null {
  const visible = visiblePart(text);
  return hasEscapes(visible) ? parseAnsi(visible, MAX_RENDERED_CHARS) : null;
}

const lineRows = new WeakMap<LogLine, LogRow>();

function lineRow(line: LogLine): LogRow {
  let row = lineRows.get(line);
  if (row === undefined) {
    const plain = stripAnsi(line.text);
    row = {
      kind: 'line',
      key: `${String(line.attempt)}:${String(line.seq)}`,
      line,
      text: displayText(line.text),
      segments: displaySegments(line.text),
      title: plain.length > MAX_RENDERED_CHARS ? plain : null,
    };
    lineRows.set(line, row);
  }
  return row;
}

export interface ScrollAnchor {
  readonly rows: readonly LogRow[];
  readonly index: number;
  readonly within: number;
}

export function lowerBound(rows: readonly LogRow[], key: LogKey): number {
  let low = 0;
  let high = rows.length;
  while (low < high) {
    const middle = (low + high) >>> 1;
    const row = rows[middle];
    if (row?.kind === 'line' && compareKeys(row.line, key) < 0) {
      low = middle + 1;
    } else {
      high = middle;
    }
  }
  return low;
}

export function anchoredScrollTop(
  anchor: ScrollAnchor,
  rows: readonly LogRow[],
  rowHeight: number,
): number | null {
  const anchored = anchor.rows[anchor.index];
  if (anchored?.kind !== 'line') {
    return null;
  }
  const index = lowerBound(rows, anchored.line);
  const survivor = rows[index];
  if (survivor?.kind !== 'line') {
    return null;
  }
  const previousIndex = lowerBound(anchor.rows, survivor.line);
  return Math.max(0, (index - previousIndex + anchor.index) * rowHeight + anchor.within);
}

export function buildRows(window: LogWindow, endStatus: string | null): readonly LogRow[] {
  const rows: LogRow[] = window.lines.map(lineRow);
  if (endStatus !== null && window.atTail) {
    rows.push({ kind: 'end', key: 'end', status: endStatus });
  }
  return rows;
}
