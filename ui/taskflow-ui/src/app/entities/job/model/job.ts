import type { JobHttpResponse } from '@core/api/generated/models/job-http-response';
import type { JobUpdatedHttpResponse } from '@core/api/generated/models/job-updated-http-response';

export type Job = Omit<JobHttpResponse, 'description' | 'terminalEnabled'>;
export type JobStatus = Job['status'];
export type JobUpdate = JobUpdatedHttpResponse;

export interface JobProgress {
  readonly status: JobStatus;
  readonly attempt: number;
  readonly reopens: number;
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
  out_of_memory: 5,
  lost: 5,
  canceled: 5,
  upstream_failed: 5,
} as const satisfies Record<JobStatus, number>;

const TERMINAL_RANK = 5;

export function isJobStatus(value: string): value is JobStatus {
  return Object.hasOwn(STATUS_RANK, value);
}

export function isTerminal(status: JobStatus): boolean {
  return STATUS_RANK[status] === TERMINAL_RANK;
}

const RETRYABLE_STATUSES = [
  'failed',
  'timed_out',
  'out_of_memory',
  'lost',
] as const satisfies readonly JobStatus[];

export function isRetryable(status: JobStatus): boolean {
  return (RETRYABLE_STATUSES as readonly JobStatus[]).includes(status);
}

export function progressOf(job: Job): JobProgress {
  return { status: job.status, attempt: job.currentAttempt, reopens: job.reopens };
}

export function progressOfUpdate(update: JobUpdate): JobProgress {
  return { status: update.status, attempt: update.attempt, reopens: update.reopens };
}

export function compareProgress(a: JobProgress, b: JobProgress): number {
  if (a.reopens !== b.reopens) {
    return a.reopens - b.reopens;
  }
  if (a.attempt !== b.attempt) {
    return a.attempt - b.attempt;
  }
  return STATUS_RANK[a.status] - STATUS_RANK[b.status];
}

export function isAhead(next: JobProgress, current: JobProgress): boolean {
  if (next.reopens !== current.reopens) {
    return next.reopens > current.reopens;
  }
  return !isTerminal(current.status) && compareProgress(next, current) > 0;
}

export function isNotBehind(next: JobProgress, current: JobProgress): boolean {
  if (next.reopens !== current.reopens) {
    return next.reopens > current.reopens;
  }
  if (isTerminal(current.status)) {
    return isTerminal(next.status) && next.attempt === current.attempt;
  }
  return compareProgress(next, current) >= 0;
}

export const SHORT_ID_LENGTH = 8;

export function shortJobId(id: string): string {
  return id.slice(-SHORT_ID_LENGTH);
}
