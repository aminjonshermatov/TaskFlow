import type { JobHttpResponse } from '@core/api/generated/models/job-http-response';
import type { JobUpdatedHttpResponse } from '@core/api/generated/models/job-updated-http-response';

export type Job = Omit<JobHttpResponse, 'description'>;
export type JobStatus = Job['status'];
export type JobUpdate = JobUpdatedHttpResponse;

export interface JobProgress {
  readonly status: JobStatus;
  readonly attempt: number;
}

const STATUS_RANK = {
  blocked: 0,
  scheduled: 1,
  queued: 2,
  running: 3,
  retrying: 4,
  succeeded: 5,
  failed: 5,
  timed_out: 5,
  lost: 5,
  canceled: 5,
  upstream_failed: 5,
} as const satisfies Record<JobStatus, number>;

const TERMINAL_RANK = 5;

export function isTerminal(status: JobStatus): boolean {
  return STATUS_RANK[status] === TERMINAL_RANK;
}

export function progressOf(job: Job): JobProgress {
  return { status: job.status, attempt: job.currentAttempt };
}

export function progressOfUpdate(update: JobUpdate): JobProgress {
  return { status: update.status, attempt: update.attempt };
}

export function compareProgress(a: JobProgress, b: JobProgress): number {
  if (a.attempt !== b.attempt) {
    return a.attempt - b.attempt;
  }
  return STATUS_RANK[a.status] - STATUS_RANK[b.status];
}

export function isAhead(next: JobProgress, current: JobProgress): boolean {
  return !isTerminal(current.status) && compareProgress(next, current) > 0;
}

export function isNotBehind(next: JobProgress, current: JobProgress): boolean {
  if (isTerminal(current.status)) {
    return isTerminal(next.status) && next.attempt === current.attempt;
  }
  return compareProgress(next, current) >= 0;
}

export const SHORT_ID_LENGTH = 8;

export function shortJobId(id: string): string {
  return id.slice(-SHORT_ID_LENGTH);
}
