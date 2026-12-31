import { jobFixture } from '../testing/job-fixtures';
import {
  type JobAttempt,
  appliedLimits,
  heldUntil,
  mergeAttempts,
  mismatchedAttempt,
} from './job-attempt';

function attempt(overrides: Partial<JobAttempt> = {}): JobAttempt {
  return {
    attempt: 1,
    workerId: 'w',
    result: null,
    exitCode: null,
    error: null,
    startedAt: null,
    finishedAt: null,
    memoryMiB: null,
    cpuMillis: null,
    terminalOpenedAt: null,
    pausedAt: null,
    pausedUntil: null,
    sandboxHeldUntil: null,
    sandboxReleasedAt: null,
    sandboxHoldRefused: false,
    ...overrides,
  };
}

describe('job attempts', () => {
  it('takes the applied limits from the last attempt that started', () => {
    const started = attempt({ memoryMiB: 1024, cpuMillis: 1000 });
    const waiting = attempt({ attempt: 2 });

    expect(appliedLimits([started, waiting])).toEqual({ memoryMiB: 1024, cpuMillis: 1000 });
    expect(appliedLimits([waiting])).toEqual({ memoryMiB: null, cpuMillis: null });
    expect(mergeAttempts([waiting], [{ ...waiting, memoryMiB: 512 }])[0]?.memoryMiB).toBe(512);
  });

  it('notices a terminal opened in a running attempt', () => {
    const opened = { ...attempt(), terminalOpenedAt: '2026-12-31T10:00:00Z' };

    expect(mergeAttempts([attempt()], [opened])[0]).toBe(opened);
  });

  it('knows how long the sandbox of the last attempt is kept', () => {
    const until = '2026-12-31T10:15:00Z';
    const now = Date.parse('2026-12-31T10:00:00Z');
    const job = jobFixture({ status: 'failed' });
    const held = attempt({ result: 'failed', sandboxHeldUntil: until });
    const released = { ...held, sandboxReleasedAt: '2026-12-31T09:59:00Z' };

    expect(heldUntil(job, [held], now)).toBe(until);
    expect(heldUntil(job, [held], Date.parse(until))).toBeNull();
    expect(heldUntil(job, [released], now)).toBeNull();
    expect(heldUntil({ ...job, status: 'queued', currentAttempt: 2 }, [held], now)).toBeNull();
    expect(heldUntil(job, [attempt()], now)).toBeNull();
    expect(mergeAttempts([held], [released])[0]).toBe(released);
  });

  it('keeps the same array when nothing changed', () => {
    const current = [attempt(), attempt({ attempt: 2 })];

    expect(mergeAttempts(current, [attempt({ attempt: 2 }), attempt()])).toBe(current);
  });

  it('replaces only changed attempts and keeps order by number', () => {
    const first = attempt({ result: 'failed' });
    const merged = mergeAttempts(
      [first, attempt({ attempt: 2 })],
      [attempt({ attempt: 2, result: 'succeeded' }), attempt({ result: 'failed' })],
    );

    expect(merged[0]).toBe(first);
    expect(merged[1]?.result).toBe('succeeded');
  });

  it('marks the last attempt when its result differs from a terminal job status', () => {
    const job = jobFixture({ status: 'canceled', currentAttempt: 2 });
    const attempts = [attempt({ result: 'failed' }), attempt({ attempt: 2, result: 'timed_out' })];

    expect(mismatchedAttempt(job, attempts)?.attempt).toBe(2);
  });

  it('marks nothing while the job runs, when results match or there are no attempts', () => {
    const attempts = [attempt({ result: 'failed' })];

    expect(mismatchedAttempt(jobFixture({ status: 'retrying' }), attempts)).toBeNull();
    expect(mismatchedAttempt(jobFixture({ status: 'failed' }), attempts)).toBeNull();
    expect(mismatchedAttempt(jobFixture({ status: 'canceled' }), [])).toBeNull();
  });
});
