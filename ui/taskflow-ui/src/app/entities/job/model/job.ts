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
  scheduled: 0,
  queued: 1,
  running: 2,
  retrying: 3,
  succeeded: 4,
  failed: 4,
  timed_out: 4,
  lost: 4,
  canceled: 4,
} as const satisfies Record<JobStatus, number>;

const TERMINAL_RANK = 4;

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
