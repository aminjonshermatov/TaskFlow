import type { Job, JobStatus, JobUpdate } from '../model/job';

export function jobFixture(overrides: Partial<Job> = {}): Job {
  return {
    id: '0194f3a2-0000-7000-8000-000000000001',
    command: 'echo hi',
    name: null,
    tags: [],
    timeoutSeconds: 60,
    memoryMiB: null,
    cpuMillis: null,
    holdMinutes: null,
    priority: 'normal',
    retry: { maxAttempts: 1, retryOn: ['lost'], backoffSeconds: 0 },
    currentAttempt: 1,
    attemptLimit: 1,
    reopens: 0,
    status: 'queued',
    createdAt: '2026-12-22T10:00:00Z',
    startAt: '2026-12-22T10:00:00Z',
    dueAt: null,
    finishedAt: null,
    runId: null,
    taskKey: null,
    triggerId: null,
    ...overrides,
  };
}

export function updateFixture(
  jobId: string,
  status: JobStatus,
  attempt: number,
  reopens = 0,
): JobUpdate {
  return { jobId, status, attempt, runId: null, reopens };
}
