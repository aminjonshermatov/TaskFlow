import { jobFixture } from '../testing/job-fixtures';
import { type JobAttempt, mergeAttempts, mismatchedAttempt } from './job-attempt';

function attempt(overrides: Partial<JobAttempt> = {}): JobAttempt {
  return {
    attempt: 1,
    workerId: 'w',
    result: null,
    exitCode: null,
    error: null,
    startedAt: null,
    finishedAt: null,
    ...overrides,
  };
}

describe('job attempts', () => {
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
