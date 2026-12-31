import type { JobAttemptHttpResponse } from '@core/api/generated/models/job-attempt-http-response';
import type { Job } from './job';
import { isTerminal } from './job';

export type JobAttempt = JobAttemptHttpResponse;

function sameAttempt(a: JobAttempt, b: JobAttempt): boolean {
  return (
    a.attempt === b.attempt &&
    a.workerId === b.workerId &&
    a.result === b.result &&
    a.exitCode === b.exitCode &&
    a.error === b.error &&
    a.startedAt === b.startedAt &&
    a.finishedAt === b.finishedAt &&
    a.memoryMiB === b.memoryMiB &&
    a.cpuMillis === b.cpuMillis &&
    a.terminalOpenedAt === b.terminalOpenedAt &&
    a.pausedUntil === b.pausedUntil &&
    a.sandboxHeldUntil === b.sandboxHeldUntil &&
    a.sandboxReleasedAt === b.sandboxReleasedAt &&
    a.sandboxHoldRefused === b.sandboxHoldRefused
  );
}

export function mergeAttempts(
  current: readonly JobAttempt[],
  next: readonly JobAttempt[],
): readonly JobAttempt[] {
  const byNumber = new Map(current.map((attempt) => [attempt.attempt, attempt]));
  const merged = [...next]
    .sort((a, b) => a.attempt - b.attempt)
    .map((attempt) => {
      const previous = byNumber.get(attempt.attempt);
      return previous !== undefined && sameAttempt(previous, attempt) ? previous : attempt;
    });
  const unchanged =
    merged.length === current.length &&
    merged.every((attempt, index) => attempt === current[index]);
  return unchanged ? current : merged;
}

export function appliedLimits(
  attempts: readonly JobAttempt[],
): Pick<JobAttempt, 'memoryMiB' | 'cpuMillis'> {
  const last = attempts.filter((attempt) => attempt.memoryMiB !== null).at(-1);
  return { memoryMiB: last?.memoryMiB ?? null, cpuMillis: last?.cpuMillis ?? null };
}

export function mismatchedAttempt(
  job: Job | undefined,
  attempts: readonly JobAttempt[],
): JobAttempt | null {
  if (job === undefined || !isTerminal(job.status)) {
    return null;
  }
  const last = attempts.at(-1);
  return last?.attempt === job.currentAttempt && last.result !== null && last.result !== job.status
    ? last
    : null;
}

export function heldUntil(
  job: Job | undefined,
  attempts: readonly JobAttempt[],
  now: number,
): string | null {
  const last = attempts.at(-1);
  if (job === undefined || !isTerminal(job.status) || last?.attempt !== job.currentAttempt) {
    return null;
  }
  const { sandboxHeldUntil, sandboxReleasedAt } = last;
  return sandboxHeldUntil !== null &&
    sandboxReleasedAt === null &&
    Date.parse(sandboxHeldUntil) > now
    ? sandboxHeldUntil
    : null;
}

export function pausedUntil(job: Job | undefined, attempts: readonly JobAttempt[]): string | null {
  const last = attempts.at(-1);
  return job?.status === 'running' && last?.attempt === job.currentAttempt
    ? last.pausedUntil
    : null;
}
