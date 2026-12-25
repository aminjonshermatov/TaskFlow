import type { JobLogPageHttpResponse } from '@core/api/generated/models/job-log-page-http-response';
import { type LogKey, type LogLine, mergeLines, sortLines } from './log-window';

export const EXPORT_PAGE_SIZE = 1_000;

export type FetchLogPage = (before: LogKey | undefined) => Promise<JobLogPageHttpResponse>;

// Pages go from the newest line backwards; for one attempt the first page starts right after it.
export async function archivedLines(fetchPage: FetchLogPage, attempt?: number): Promise<LogLine[]> {
  const pages: (readonly LogLine[])[] = [];
  let before: LogKey | undefined =
    attempt === undefined ? undefined : { attempt: attempt + 1, seq: 0 };
  for (;;) {
    const page = await fetchPage(before);
    const own =
      attempt === undefined ? page.lines : page.lines.filter((line) => line.attempt === attempt);
    pages.unshift(own);
    const first = page.lines[0];
    if (
      page.nextBefore === null ||
      (attempt !== undefined && first !== undefined && first.attempt < attempt)
    ) {
      break;
    }
    before = page.nextBefore;
  }
  return pages.flat();
}

export function withLoaded(
  archived: readonly LogLine[],
  loaded: readonly LogLine[],
  attempt?: number,
): readonly LogLine[] {
  const extra = attempt === undefined ? loaded : loaded.filter((line) => line.attempt === attempt);
  return mergeLines(sortLines(archived), sortLines(extra));
}

export function formatLog(lines: readonly LogLine[], withTime: boolean): string {
  return lines
    .map((line) => {
      const text = line.text.endsWith('\n') ? line.text : `${line.text}\n`;
      return withTime ? `${line.ts} ${text}` : text;
    })
    .join('');
}

export function byAttempt(lines: readonly LogLine[]): Map<number, LogLine[]> {
  const attempts = new Map<number, LogLine[]>();
  for (const line of lines) {
    const own = attempts.get(line.attempt);
    if (own === undefined) {
      attempts.set(line.attempt, [line]);
    } else {
      own.push(line);
    }
  }
  return attempts;
}
